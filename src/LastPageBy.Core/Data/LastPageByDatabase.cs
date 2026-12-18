using LastPageBy.Core.Models;
using SQLite;

namespace LastPageBy.Core.Data;

/// <summary>Owns the single connection. Opens and upgrades the database on first use.</summary>
public sealed class LastPageByDatabase(AppPaths paths) : IAsyncDisposable
{
    private const string ReminderMinutes = "ReminderMinutes";
    private const int NoReminder = -1;
    private const int MinutesInDay = 24 * 60;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private SQLiteAsyncConnection? _connection;

    public async Task<SQLiteAsyncConnection> GetConnectionAsync()
    {
        if (_connection is { } open)
            return open;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return _connection ??= await OpenAsync(paths.DatabasePath).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Closes the connection, swaps files, and lets the next use reopen.</summary>
    internal async Task WhileClosedAsync(Action action)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection is { } open)
            {
                _connection = null;
                await open.CloseAsync().ConfigureAwait(false);
            }

            action();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<LibraryData> LoadAsync()
    {
        var db = await GetConnectionAsync().ConfigureAwait(false);
        var data = new LibraryData([], [], [], null, [], [], []);

        // One transaction, so a write in between cannot produce a half-updated picture.
        await db.RunInTransactionAsync(c => data = new LibraryData(
            c.Table<Book>().ToList(),
            c.Table<ReadThrough>().ToList(),
            c.Table<ReadingSession>().ToList(),
            c.Table<ActiveTimer>().FirstOrDefault(),
            c.Table<Tag>().ToList(),
            c.Table<BookTag>().ToList(),
            c.Table<Note>().ToList())).ConfigureAwait(false);
        return data;
    }

    public async Task<AppSettings> GetSettingsAsync()
    {
        var db = await GetConnectionAsync().ConfigureAwait(false);
        var values = (await db.Table<Setting>().ToListAsync().ConfigureAwait(false))
            .ToDictionary(s => s.Key, s => s.Value);

        return new AppSettings
        {
            WordsPerPage = Read(nameof(AppSettings.WordsPerPage), AppSettings.DefaultWordsPerPage, 1, 5000),
            DayEndHour = Read(nameof(AppSettings.DayEndHour), AppSettings.DefaultDayEndHour, 0, 11),
            DailyPageGoal = Read(nameof(AppSettings.DailyPageGoal), 0, 0, 5000),
            YearlyBookGoal = Read(nameof(AppSettings.YearlyBookGoal), 0, 0, 1000),
            ReminderAt = Read(ReminderMinutes, NoReminder, NoReminder, MinutesInDay - 1) is var minutes and not NoReminder
                ? TimeOnly.MinValue.AddMinutes(minutes)
                : null,
        };

        int Read(string key, int fallback, int min, int max) =>
            values.TryGetValue(key, out var text) && int.TryParse(text, out var value) && value >= min && value <= max
                ? value
                : fallback;
    }

    public async Task SaveSettingsAsync(AppSettings settings)
    {
        if (settings.WordsPerPage is < 1 or > 5000)
            throw new TrackerException("Words per page must be between 1 and 5000.");
        if (settings.DayEndHour is < 0 or > 11)
            throw new TrackerException("The day can end between midnight and 11am.");
        if (settings.DailyPageGoal is < 0 or > 5000)
            throw new TrackerException("A daily goal can be up to 5,000 pages.");
        if (settings.YearlyBookGoal is < 0 or > 1000)
            throw new TrackerException("A yearly goal can be up to 1,000 books.");

        var db = await GetConnectionAsync().ConfigureAwait(false);
        await db.RunInTransactionAsync(c =>
        {
            Write(nameof(AppSettings.WordsPerPage), settings.WordsPerPage);
            Write(nameof(AppSettings.DayEndHour), settings.DayEndHour);
            Write(nameof(AppSettings.DailyPageGoal), settings.DailyPageGoal);
            Write(nameof(AppSettings.YearlyBookGoal), settings.YearlyBookGoal);
            Write(ReminderMinutes, settings.ReminderAt is { } time ? time.Hour * 60 + time.Minute : NoReminder);

            void Write(string key, int value) => c.InsertOrReplace(new Setting { Key = key, Value = $"{value}" });
        }).ConfigureAwait(false);
    }

    private static async Task<SQLiteAsyncConnection> OpenAsync(string path)
    {
        SQLitePCL.Batteries_V2.Init();
        var db = new SQLiteAsyncConnection(path,
            SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.FullMutex);
        try
        {
            await db.ExecuteAsync("PRAGMA foreign_keys = ON").ConfigureAwait(false);
            await Task.Run(() =>
            {
                var connection = db.GetConnection();
                using (connection.Lock())
                    Migrations.Apply(connection);
            }).ConfigureAwait(false);
            return db;
        }
        catch
        {
            await db.CloseAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await WhileClosedAsync(static () => { }).ConfigureAwait(false);
        _gate.Dispose();
    }
}

public sealed record LibraryData(
    IReadOnlyList<Book> Books,
    IReadOnlyList<ReadThrough> ReadThroughs,
    IReadOnlyList<ReadingSession> Sessions,
    ActiveTimer? Timer,
    IReadOnlyList<Tag> Tags,
    IReadOnlyList<BookTag> BookTags,
    IReadOnlyList<Note> Notes);
