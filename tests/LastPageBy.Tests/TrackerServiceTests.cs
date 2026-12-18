using LastPageBy.Core;
using LastPageBy.Core.Models;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Tracking;

namespace LastPageBy.Tests;

public class TrackerServiceTests
{
    private static readonly DateOnly June1 = new(2026, 6, 1);

    [Fact]
    public async Task Starting_mid_book_counts_towards_progress_but_not_as_read_today()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync(pages: 400, startAt: 120);

        Assert.Equal(0.3, book.Current.Timeline.Fraction, 6);
        Assert.Equal(0, await app.PagesOnAsync(June1));

        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 150);

        var library = await app.Tracker.GetLibraryAsync();
        Assert.Equal(30, library.Totals(June1, June1).Pages);
        Assert.Equal(30 * 275, library.Totals(June1, June1).Words);
        Assert.Equal(150, library.AllTime().Pages);
    }

    [Theory]
    [InlineData("2026-06-02 01:00", "2026-06-01")]
    [InlineData("2026-06-02 02:59", "2026-06-01")]
    [InlineData("2026-06-02 03:00", "2026-06-02")]
    public async Task Late_night_reading_belongs_to_the_evening_before(string now, string expectedDay)
    {
        await using var app = new TestApp(now);
        var book = await app.AddReadingAsync();
        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 10);

        Assert.Equal(10, await app.PagesOnAsync(DateOnly.Parse(expectedDay)));
    }

    [Fact]
    public async Task Changing_when_the_day_ends_moves_past_reading()
    {
        await using var app = new TestApp("2026-06-02 01:00");
        var book = await app.AddReadingAsync();
        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 10);

        await app.Database.SaveSettingsAsync(new AppSettings { DayEndHour = 0 });

        Assert.Equal(0, await app.PagesOnAsync(June1));
        Assert.Equal(10, await app.PagesOnAsync(June1.AddDays(1)));
    }

    [Fact]
    public async Task Order_survives_the_hour_that_repeats_when_clocks_go_back()
    {
        // UK clocks go back at 2am on 25 October 2026: 01:30 happens twice.
        await using var app = new TestApp("2026-10-25 00:30");
        var book = await app.AddReadingAsync();
        var id = book.Current.ReadThrough.Id;

        app.Clock.Advance(TimeSpan.FromMinutes(75)); // 01:45, first time round
        await app.Tracker.LogProgressAsync(id, 20);
        app.Clock.Advance(TimeSpan.FromMinutes(30)); // 01:15, second time round
        await app.Tracker.LogProgressAsync(id, 35);

        var entries = (await app.BookAsync(book.Book.Id)).Current.Timeline.Entries;
        Assert.True(entries[1].Session.LoggedLocal < entries[0].Session.LoggedLocal);
        Assert.Equal([20.0, 15.0], entries.Select(e => e.Pages));
    }

    [Fact]
    public async Task Backdating_into_the_hour_skipped_when_clocks_go_forward_is_accepted()
    {
        await using var app = new TestApp("2026-03-29 12:00");
        var book = await app.AddReadingAsync();

        await app.Tracker.SaveSessionAsync(book.Current.ReadThrough.Id, null, new DateTime(2026, 3, 29, 1, 30, 0), 12, null);

        Assert.Equal(12, await app.PagesOnAsync(new DateOnly(2026, 3, 28)));
    }

    [Fact]
    public async Task Editing_a_middle_session_rebalances_its_neighbour()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync();
        var id = book.Current.ReadThrough.Id;
        foreach (var page in new[] { 50, 100, 150 })
        {
            await app.Tracker.LogProgressAsync(id, page);
            app.AdvanceDays(1);
        }

        var middle = (await app.BookAsync(book.Book.Id)).Current.Timeline.Entries[1].Session;
        await app.Tracker.SaveSessionAsync(id, middle.Id, middle.LoggedLocal, 120, 1800);

        var timeline = (await app.BookAsync(book.Book.Id)).Current.Timeline;
        Assert.Equal([50.0, 70.0, 30.0], timeline.Entries.Select(e => e.Pages));
        Assert.Equal(150, timeline.PagesRead);
    }

    [Fact]
    public async Task Deleting_a_session_passes_its_pages_to_the_next()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync();
        var id = book.Current.ReadThrough.Id;
        await app.Tracker.LogProgressAsync(id, 50);
        app.AdvanceDays(1);
        await app.Tracker.LogProgressAsync(id, 80);

        var first = (await app.BookAsync(book.Book.Id)).Current.Timeline.Entries[0].Session;
        await app.Tracker.DeleteSessionAsync(first.Id);

        Assert.Equal(0, await app.PagesOnAsync(June1));
        Assert.Equal(80, await app.PagesOnAsync(June1.AddDays(1)));
    }

    [Fact]
    public async Task Backdated_session_slots_into_place()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync();
        var id = book.Current.ReadThrough.Id;
        app.AdvanceDays(2);
        await app.Tracker.LogProgressAsync(id, 100);

        await app.Tracker.SaveSessionAsync(id, null, new DateTime(2026, 5, 30, 21, 0, 0), 40, null);

        Assert.Equal(40, await app.PagesOnAsync(new DateOnly(2026, 5, 30)));
        Assert.Equal(60, await app.PagesOnAsync(June1.AddDays(2)));
        Assert.Equal(new DateTime(2026, 5, 30), (await app.BookAsync(book.Book.Id)).Current.ReadThrough.StartedOn);
    }

    [Fact]
    public async Task Impossible_history_is_refused_and_changes_nothing()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync();
        var id = book.Current.ReadThrough.Id;
        await app.Tracker.LogProgressAsync(id, 50);

        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.LogProgressAsync(id, 30));
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.LogProgressAsync(id, 50));
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.LogProgressAsync(id, 401));
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.LogProgressAsync(id, double.NaN));
        await Assert.ThrowsAsync<TrackerException>(() =>
            app.Tracker.SaveSessionAsync(id, null, new DateTime(2026, 5, 30), 60, null));
        await Assert.ThrowsAsync<TrackerException>(() =>
            app.Tracker.SaveSessionAsync(id, null, new DateTime(2026, 7, 1), 60, null));

        Assert.Single((await app.BookAsync(book.Book.Id)).Current.Timeline.Entries);
    }

    [Fact]
    public async Task Correcting_a_typo_replaces_the_last_entry()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync();
        var id = book.Current.ReadThrough.Id;
        await app.Tracker.LogProgressAsync(id, 20);
        await app.Tracker.LogProgressAsync(id, 250);

        await app.Tracker.CorrectLastAsync(id, 25);

        Assert.Equal(25, await app.PagesOnAsync(June1));
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.CorrectLastAsync(id, 10));
    }

    [Fact]
    public async Task Correcting_with_no_entries_moves_the_starting_point()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync(startAt: 120);

        await app.Tracker.CorrectLastAsync(book.Current.ReadThrough.Id, 102);

        var timeline = (await app.BookAsync(book.Book.Id)).Current.Timeline;
        Assert.Equal(102, timeline.CurrentPosition);
        Assert.Equal(0, timeline.PagesRead);
    }

    [Fact]
    public async Task Moving_back_counts_nothing_and_rereading_counts_again()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync();
        var id = book.Current.ReadThrough.Id;
        await app.Tracker.LogProgressAsync(id, 100);
        await app.Tracker.MoveBackAsync(id, 60);

        Assert.Equal(100, await app.PagesOnAsync(June1));
        Assert.Equal(340, (await app.BookAsync(book.Book.Id)).Current.Timeline.RemainingPages);

        await app.Tracker.LogProgressAsync(id, 110);
        Assert.Equal(150, await app.PagesOnAsync(June1));
    }

    [Fact]
    public async Task Percent_books_convert_to_pages_and_words()
    {
        await using var app = new TestApp();
        var id = await app.Tracker.AddBookAsync(
            new Book { Title = "Ebook", TotalPages = 300, TotalWords = 90_000 },
            new NewReadThrough(ReadingStatus.Reading, TrackingMode.Percent, 10));
        var book = await app.BookAsync(id);

        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 35);

        var totals = (await app.Tracker.GetLibraryAsync()).Totals(June1, June1);
        Assert.Equal(75, totals.Pages, 6);
        Assert.Equal(22_500, totals.Words, 6);
        await Assert.ThrowsAsync<TrackerException>(() =>
            app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 101));
    }

    [Fact]
    public async Task Last_reading_page_decides_when_a_book_is_done()
    {
        await using var app = new TestApp();
        var id = await app.Tracker.AddBookAsync(
            new Book { Title = "History", TotalPages = 500, LastReadingPage = 400 },
            new NewReadThrough(ReadingStatus.Reading, TrackingMode.Page));
        var readThrough = (await app.BookAsync(id)).Current.ReadThrough.Id;

        await app.Tracker.LogProgressAsync(readThrough, 400);

        var view = (await app.BookAsync(id)).Current;
        Assert.True(view.Timeline.IsAtEnd);
        Assert.Equal(1, view.Timeline.Fraction);
        Assert.Equal(PredictionKind.Done, view.Prediction!.Kind);
    }

    [Fact]
    public async Task Switching_to_percent_and_back_keeps_the_place()
    {
        await using var app = new TestApp();
        var added = await app.AddReadingAsync(pages: 400, startAt: 40);
        await app.Tracker.LogProgressAsync(added.Current.ReadThrough.Id, 130);

        await app.Tracker.UpdateBookAsync(added.Book, TrackingMode.Percent);
        var percent = (await app.BookAsync(added.Book.Id)).Current;
        Assert.Equal(32.5, percent.Timeline.CurrentPosition, 6);
        Assert.Equal(90, percent.Timeline.PagesRead, 6);

        await app.Tracker.UpdateBookAsync(added.Book, TrackingMode.Page);
        var page = (await app.BookAsync(added.Book.Id)).Current;
        Assert.Equal(130, page.Timeline.CurrentPosition);
        Assert.Equal(90, page.Timeline.PagesRead);
    }

    [Fact]
    public async Task Page_count_cannot_shrink_below_pages_already_logged()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync(pages: 400);
        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 300);

        book.Book.TotalPages = 200;
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.UpdateBookAsync(book.Book, TrackingMode.Page));

        Assert.Equal(400, (await app.BookAsync(book.Book.Id)).Book.TotalPages);
    }

    [Fact]
    public async Task Finishing_logs_the_rest_and_rereading_keeps_the_old_history()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync(pages: 200);
        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 150);
        app.AdvanceDays(1);

        await app.Tracker.FinishAsync(book.Current.ReadThrough.Id, June1.AddDays(1), 4, "  Good.  ");

        var finished = await app.BookAsync(book.Book.Id);
        Assert.Equal(ReadingStatus.Finished, finished.Status);
        Assert.Equal("Good.", finished.Current.ReadThrough.Review);
        Assert.Equal(50, await app.PagesOnAsync(June1.AddDays(1)));
        Assert.Null(finished.Current.Prediction);

        await app.Tracker.ReadAgainAsync(book.Book.Id);
        await app.Tracker.LogProgressAsync((await app.BookAsync(book.Book.Id)).Current.ReadThrough.Id, 30);

        var again = await app.BookAsync(book.Book.Id);
        Assert.Equal(2, again.ReadThroughs.Count);
        Assert.Equal(30, again.Current.Timeline.CurrentPosition);
        Assert.Equal(200, again.ReadThroughs[1].Timeline.PagesRead);
        Assert.Equal(230, (await app.Tracker.GetLibraryAsync()).AllTime().Pages);
    }

    [Fact]
    public async Task Finishing_on_an_earlier_day_logs_the_pages_there()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync(pages: 200);
        var id = book.Current.ReadThrough.Id;
        await app.Tracker.LogProgressAsync(id, 150);
        app.AdvanceDays(5);

        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.FinishAsync(id, June1.AddDays(-1), null, null));
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.FinishAsync(id, June1.AddDays(6), null, null));
        await app.Tracker.FinishAsync(id, June1, null, null);

        Assert.Equal(200, await app.PagesOnAsync(June1));
    }

    [Fact]
    public async Task Paused_weeks_do_not_drag_the_pace_down()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync(pages: 1000);
        var id = book.Current.ReadThrough.Id;
        for (var day = 1; day <= 5; day++)
        {
            await app.Tracker.LogProgressAsync(id, day * 40);
            app.AdvanceDays(1);
        }

        await app.Tracker.PauseAsync(id);
        Assert.Null((await app.BookAsync(book.Book.Id)).Current.Prediction);
        app.AdvanceDays(20);
        await app.Tracker.ResumeAsync(id);
        await app.Tracker.LogProgressAsync(id, 240);
        app.AdvanceDays(1);
        await app.Tracker.LogProgressAsync(id, 280);

        var prediction = (await app.BookAsync(book.Book.Id)).Current.Prediction!;
        Assert.Equal(PredictionKind.Estimate, prediction.Kind);
        Assert.InRange(prediction.PagesPerDay, 20, 40);
    }

    [Fact]
    public async Task Books_in_progress_share_the_usual_pace()
    {
        await using var app = new TestApp();
        var first = await app.AddReadingAsync(title: "First");
        for (var day = 1; day <= 4; day++)
        {
            await app.Tracker.LogProgressAsync(first.Current.ReadThrough.Id, day * 40);
            app.AdvanceDays(1);
        }

        var second = await app.AddReadingAsync(title: "Second");

        Assert.Equal(20, second.Current.Prediction!.PagesPerDay, 6);
    }

    [Fact]
    public async Task Deleting_a_book_removes_its_history()
    {
        await using var app = new TestApp();
        var book = await app.AddReadingAsync();
        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 10);

        await app.Tracker.DeleteBookAsync(book.Book.Id);

        var data = await app.Database.LoadAsync();
        Assert.Empty(data.Books);
        Assert.Empty(data.ReadThroughs);
        Assert.Empty(data.Sessions);
    }

    [Fact]
    public async Task Want_to_read_must_be_started_before_logging()
    {
        await using var app = new TestApp();
        var id = await app.Tracker.AddBookAsync(
            new Book { Title = "Later", TotalPages = 100 },
            new NewReadThrough(ReadingStatus.WantToRead, TrackingMode.Page));
        var readThrough = (await app.BookAsync(id)).Current.ReadThrough.Id;

        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.LogProgressAsync(readThrough, 10));
        await app.Tracker.StartAsync(readThrough);
        await app.Tracker.LogProgressAsync(readThrough, 10);

        Assert.Equal(10, await app.PagesOnAsync(June1));
    }
}
