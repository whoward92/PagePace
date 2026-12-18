using Microsoft.Extensions.Time.Testing;
using LastPageBy.Core.Backup;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Tracking;

namespace LastPageBy.Tests;

/// <summary>A real database in its own temporary folder, with a clock the test controls.</summary>
public sealed class TestApp : IAsyncDisposable
{
    public static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "lastpageby-tests", Guid.NewGuid().ToString("N"));

    public TestApp(string startLocal = "2026-06-01 20:00")
    {
        Clock.SetLocalTimeZone(London);
        Clock.SetUtcNow(TimeZoneInfo.ConvertTimeToUtc(DateTime.Parse(startLocal), London));
        Paths = new AppPaths(Path.Combine(_root, "data"), Path.Combine(_root, "temp"));
        Database = new LastPageByDatabase(Paths);
        Tracker = new TrackerService(Database, Clock);
        Backup = new BackupService(Database, Paths, Clock);
    }

    // Starts in the past because a fake clock refuses to go backwards.
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public AppPaths Paths { get; }

    public LastPageByDatabase Database { get; }

    public TrackerService Tracker { get; }

    public BackupService Backup { get; }

    public string Root => _root;

    public void AdvanceDays(int days) => Clock.Advance(TimeSpan.FromDays(days));

    public async Task<BookView> AddReadingAsync(
        int pages = 400, double startAt = 0, TrackingMode mode = TrackingMode.Page, string title = "Book")
    {
        var id = await Tracker.AddBookAsync(
            new Book { Title = title, TotalPages = pages },
            new NewReadThrough(ReadingStatus.Reading, mode, startAt));
        return await BookAsync(id);
    }

    public async Task<BookView> BookAsync(int bookId) =>
        (await Tracker.GetLibraryAsync()).Find(bookId) ?? throw new InvalidOperationException("Book not found");

    public async Task<double> PagesOnAsync(DateOnly day) =>
        (await Tracker.GetLibraryAsync()).Totals(day, day).Pages;

    public async ValueTask DisposeAsync()
    {
        await Database.DisposeAsync();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
