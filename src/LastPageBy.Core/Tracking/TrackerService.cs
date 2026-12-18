using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Progress;
using SQLite;

namespace LastPageBy.Core.Tracking;

public sealed record NewReadThrough(
    ReadingStatus Status,
    TrackingMode TrackingMode,
    double StartPosition = 0,
    DateOnly? StartedOn = null);

/// <summary>Every change to books and reading history goes through here, so the rules hold everywhere.</summary>
public sealed partial class TrackerService(LastPageByDatabase database, TimeProvider clock)
{
    /// <summary>Raised after anything was saved. Can come on any thread.</summary>
    public event Action? Changed;

    /// <summary>A shorter break than this is ordinary reading rhythm, so resuming keeps the pace history.</summary>
    private static readonly TimeSpan BreakThatResetsPace = TimeSpan.FromDays(3);

    public DateTime NowUtc => UtcNow;

    public DateTime NowLocal => clock.GetLocalNow().DateTime;

    public async Task<Library> GetLibraryAsync()
    {
        var settings = await database.GetSettingsAsync().ConfigureAwait(false);
        var data = await database.LoadAsync().ConfigureAwait(false);
        return Library.Build(data, settings, NowLocal);
    }

    // ---- Books ----------------------------------------------------------------------------

    public async Task<int> AddBookAsync(Book book, NewReadThrough reading, IReadOnlyList<string>? tags = null)
    {
        Require(reading.Status is ReadingStatus.WantToRead or ReadingStatus.Reading,
            "Add the book as want to read or reading.");
        Clean(book);

        var today = await TodayAsync().ConfigureAwait(false);
        Require(reading.StartedOn is null || reading.StartedOn <= today, "The start date can't be in the future.");

        var isReading = reading.Status == ReadingStatus.Reading;
        var readThrough = new ReadThrough
        {
            Status = reading.Status,
            TrackingMode = reading.TrackingMode,
            StartPosition = isReading ? reading.StartPosition : 0,
            TrackedFromLocal = NowLocal,
            StartedOn = isReading ? ToDateTime(reading.StartedOn ?? today) : null,
            CreatedUtc = UtcNow,
        };
        Timeline.Validate(book, readThrough, []);
        book.CreatedUtc = UtcNow;

        await WriteAsync(c =>
        {
            c.Insert(book);
            readThrough.BookId = book.Id;
            readThrough.QueueOrder = NextQueueOrder(c);
            c.Insert(readThrough);
            SetTags(c, book.Id, tags ?? []);
        }).ConfigureAwait(false);
        return book.Id;
    }

    /// <summary>Saves book details. Existing entries must still fit the new page count.</summary>
    /// <param name="tags">Replaces the book's tags, or leaves them alone when null.</param>
    public async Task UpdateBookAsync(Book book, TrackingMode currentMode, IReadOnlyList<string>? tags = null)
    {
        Clean(book);
        await WriteAsync(c =>
        {
            var stored = c.Find<Book>(book.Id) ?? throw new TrackerException("That book no longer exists.");
            var readThroughs = c.Table<ReadThrough>().Where(r => r.BookId == book.Id).ToList();
            var currentId = readThroughs.Max(r => r.Id);

            foreach (var readThrough in readThroughs)
            {
                var sessions = SessionsOf(c, readThrough.Id);
                if (readThrough.Id == currentId && readThrough.TrackingMode != currentMode)
                {
                    ConvertUnits(stored, book, readThrough, sessions, currentMode);
                    c.Update(readThrough);
                    foreach (var session in sessions)
                        c.Update(session);
                }

                Timeline.Validate(book, readThrough, sessions);
            }

            book.CreatedUtc = stored.CreatedUtc;
            c.Update(book);
            if (tags is not null)
                SetTags(c, book.Id, tags);
        }).ConfigureAwait(false);
    }

    /// <summary>Deletes the book with all its read-throughs, sessions and notes.</summary>
    public Task DeleteBookAsync(int bookId) =>
        WriteAsync(c =>
        {
            c.Delete<Book>(bookId);
            RemoveUnusedTags(c);
        });

    // ---- Status ---------------------------------------------------------------------------

    public async Task StartAsync(int readThroughId)
    {
        var today = await TodayAsync().ConfigureAwait(false);
        await ChangeAsync(readThroughId, (_, r) =>
        {
            Require(r.Status == ReadingStatus.WantToRead, "This book has already been started.");
            r.Status = ReadingStatus.Reading;
            r.StartedOn = ToDateTime(today);
            r.TrackedFromLocal = NowLocal;
        }).ConfigureAwait(false);
    }

    public Task PauseAsync(int readThroughId) => ChangeAsync(readThroughId, (c, r) =>
    {
        RequireNotTimed(c, readThroughId);
        Require(r.Status == ReadingStatus.Reading, "Only a book you are reading can be paused.");
        r.Status = ReadingStatus.Paused;
    });

    /// <summary>Back to reading from paused, or undoes finishing or abandoning.</summary>
    public Task ResumeAsync(int readThroughId) => WriteAsync(c =>
    {
        var (_, r, sessions) = Load(c, readThroughId);
        Require(r.Status is ReadingStatus.Paused or ReadingStatus.Finished or ReadingStatus.Abandoned,
            "This book is not paused or closed.");
        r.Status = ReadingStatus.Reading;
        r.FinishedOn = null;

        // Time away says nothing about pace, so after a real break the count of silent days restarts.
        var lastActive = sessions.Select(s => s.LoggedLocal).Append(r.TrackedFromLocal).Max();
        if (NowLocal - lastActive > BreakThatResetsPace)
            r.TrackedFromLocal = NowLocal;
        c.Update(r);
    });

    public Task AbandonAsync(int readThroughId) => ChangeAsync(readThroughId, (c, r) =>
    {
        RequireNotTimed(c, readThroughId);
        Require(r.Status is ReadingStatus.Reading or ReadingStatus.Paused, "Only a started book can be abandoned.");
        r.Status = ReadingStatus.Abandoned;
    });

    /// <summary>Finishes the book, logging whatever was left as read on the finish day.</summary>
    public async Task FinishAsync(int readThroughId, DateOnly finishedOn, int? rating, string? review)
    {
        Require(rating is null or (>= 1 and <= 5), "Rate from 1 to 5 stars.");

        var settings = await database.GetSettingsAsync().ConfigureAwait(false);
        var today = ReadingDay.Of(NowLocal, settings.DayEndHour);
        Require(finishedOn <= today, "The finish date can't be in the future.");

        await WriteAsync(c =>
        {
            var (book, readThrough, sessions) = Load(c, readThroughId);
            Require(readThrough.Status is ReadingStatus.Reading or ReadingStatus.Paused,
                "Only a started book can be finished.");
            RequireNotTimed(c, readThroughId);
            Require(readThrough.StartedOn is null || finishedOn >= DateOnly.FromDateTime(readThrough.StartedOn.Value),
                "The finish date can't be before you started.");

            var timeline = Timeline.Build(book, readThrough, sessions, settings.DayEndHour);
            if (timeline.Entries.Count > 0 && timeline.Entries[^1].Day > finishedOn)
            {
                throw new TrackerException(
                    $"You logged reading on {timeline.Entries[^1].Day:d MMM}, after that finish date.");
            }

            if (readThrough.IsPlaceUnknown(sessions.Count))
            {
                readThrough.StartPosition = timeline.EndPosition;
            }
            else if (!timeline.IsAtEnd)
            {
                // For an earlier day, use its last minute so it lands after everything logged that day.
                var last = finishedOn == today
                    ? NewSessionNow(readThroughId)
                    : NewSessionAt(readThroughId, ToDateTime(finishedOn).AddDays(1).AddHours(settings.DayEndHour).AddMinutes(-1));
                last.EndPosition = timeline.EndPosition;
                AddValidated(c, book, readThrough, sessions, last);
            }

            readThrough.Status = ReadingStatus.Finished;
            readThrough.FinishedOn = ToDateTime(finishedOn);
            readThrough.Rating = rating;
            readThrough.Review = string.IsNullOrWhiteSpace(review) ? null : review.Trim();
            c.Update(readThrough);
        }).ConfigureAwait(false);
    }

    /// <summary>Starts again from the beginning, keeping earlier read-throughs.</summary>
    public async Task ReadAgainAsync(int bookId)
    {
        var today = await TodayAsync().ConfigureAwait(false);
        await WriteAsync(c =>
        {
            var latest = c.Table<ReadThrough>().Where(r => r.BookId == bookId).OrderByDescending(r => r.Id).FirstOrDefault()
                ?? throw new TrackerException("That book no longer exists.");
            Require(latest.Status is ReadingStatus.Finished or ReadingStatus.Abandoned,
                "Finish or abandon this read before starting another.");

            c.Insert(new ReadThrough
            {
                BookId = bookId,
                Status = ReadingStatus.Reading,
                TrackingMode = latest.TrackingMode,
                TrackedFromLocal = NowLocal,
                StartedOn = ToDateTime(today),
                CreatedUtc = UtcNow,
            });
        }).ConfigureAwait(false);
    }

    // ---- Reading history ------------------------------------------------------------------

    /// <summary>"I'm now on page X". Lower positions must go through one of the next two methods.</summary>
    public Task LogProgressAsync(int readThroughId, double position, int? durationSeconds = null) =>
        WriteAsync(c =>
        {
            var (book, readThrough, sessions) = Load(c, readThroughId);
            Require(readThrough.Status == ReadingStatus.Reading, "Start or resume this book before logging pages.");

            var current = Timeline.InOrder(sessions).LastOrDefault()?.EndPosition ?? readThrough.StartPosition;
            Require(position != current, $"You're already at {Timeline.Describe(current, readThrough.TrackingMode)}.");

            var session = NewSessionNow(readThroughId);
            session.EndPosition = position;
            session.DurationSeconds = durationSeconds;
            AddValidated(c, book, readThrough, sessions, session);
        });

    /// <summary>The last entry was a mistake: replace its position.</summary>
    public Task CorrectLastAsync(int readThroughId, double position) =>
        WriteAsync(c =>
        {
            var (book, readThrough, sessions) = Load(c, readThroughId);
            var last = Timeline.InOrder(sessions).LastOrDefault();
            if (last is null)
                readThrough.StartPosition = position;
            else
                last.EndPosition = position;

            Timeline.Validate(book, readThrough, sessions);
            c.Update((object?)last ?? readThrough);
        });

    /// <summary>The reader really went back. Moves the bookmark and counts no pages.</summary>
    public Task MoveBackAsync(int readThroughId, double position) =>
        WriteAsync(c =>
        {
            var (book, readThrough, sessions) = Load(c, readThroughId);
            Require(readThrough.Status == ReadingStatus.Reading, "Start or resume this book before moving your place.");

            var session = NewSessionNow(readThroughId);
            session.EndPosition = position;
            session.Kind = SessionKind.MovedBack;
            AddValidated(c, book, readThrough, sessions, session);
        });

    /// <summary>Adds a backdated session, or edits one when <paramref name="sessionId"/> is given.</summary>
    public async Task SaveSessionAsync(
        int readThroughId, int? sessionId, DateTime loggedLocal, double position, int? durationSeconds)
    {
        loggedLocal = DateTime.SpecifyKind(loggedLocal, DateTimeKind.Unspecified);
        Require(loggedLocal <= NowLocal, "That time is in the future.");
        Require(durationSeconds is null or (> 0 and <= 24 * 60 * 60),
            "Reading time must be between 1 minute and 24 hours.");
        var settings = await database.GetSettingsAsync().ConfigureAwait(false);

        await WriteAsync(c =>
        {
            var (book, readThrough, sessions) = Load(c, readThroughId);
            Require(readThrough.Status != ReadingStatus.WantToRead, "Start this book before logging pages.");

            var session = sessionId is null
                ? NewSessionAt(readThroughId, loggedLocal)
                : sessions.FirstOrDefault(s => s.Id == sessionId)
                    ?? throw new TrackerException("That entry no longer exists.");
            var wasTracked = sessionId is null || session.LoggedLocal >= readThrough.TrackedFromLocal;

            // Leave the stored instant alone unless the time changed: local time is ambiguous when clocks go back.
            if (session.LoggedLocal != loggedLocal)
            {
                session.LoggedLocal = loggedLocal;
                session.LoggedUtc = ToUtc(loggedLocal);
            }

            session.EndPosition = position;
            session.DurationSeconds = durationSeconds;

            if (sessionId is null)
            {
                AddValidated(c, book, readThrough, sessions, session);
            }
            else
            {
                Timeline.Validate(book, readThrough, sessions);
                c.Update(session);
            }

            // Reading from before the recorded start moves the start to match.
            var day = ToDateTime(ReadingDay.Of(loggedLocal, settings.DayEndHour));
            if (readThrough.StartedOn > day)
                readThrough.StartedOn = day;
            if (wasTracked && readThrough.TrackedFromLocal > loggedLocal)
                readThrough.TrackedFromLocal = loggedLocal;
            c.Update(readThrough);
        }).ConfigureAwait(false);
    }

    /// <summary>Removes an entry. Its pages fall to the next one, since that page was still reached.</summary>
    public Task DeleteSessionAsync(int sessionId) =>
        WriteAsync(c =>
        {
            var session = c.Find<ReadingSession>(sessionId);
            if (session is null)
                return;

            var (book, readThrough, sessions) = Load(c, session.ReadThroughId);
            Timeline.Validate(book, readThrough, sessions.Where(s => s.Id != sessionId));
            c.Delete(session);
        });

    // ---- Helpers --------------------------------------------------------------------------

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    private async Task<DateOnly> TodayAsync()
    {
        var settings = await database.GetSettingsAsync().ConfigureAwait(false);
        return ReadingDay.Of(NowLocal, settings.DayEndHour);
    }

    private ReadingSession NewSessionNow(int readThroughId)
    {
        // Both values from one reading of the clock, so the hour that repeats when clocks go back is not ambiguous.
        var now = clock.GetLocalNow();
        return new ReadingSession
        {
            ReadThroughId = readThroughId,
            LoggedLocal = now.DateTime,
            LoggedUtc = now.UtcDateTime,
        };
    }

    private ReadingSession NewSessionAt(int readThroughId, DateTime local) => new()
    {
        ReadThroughId = readThroughId,
        LoggedLocal = local,
        LoggedUtc = ToUtc(local),
    };

    private DateTime ToUtc(DateTime local)
    {
        // A time skipped when clocks go forward never happened; the hour after it did.
        if (clock.LocalTimeZone.IsInvalidTime(local))
            local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, clock.LocalTimeZone);
    }

    private static void AddValidated(
        SQLiteConnection c, Book book, ReadThrough readThrough, List<ReadingSession> sessions, ReadingSession added)
    {
        Timeline.Validate(book, readThrough, sessions.Append(added));
        c.Insert(added);
    }

    /// <summary>Re-expresses a history in another unit, against the page count it was entered for.</summary>
    private static void ConvertUnits(
        Book from, Book to, ReadThrough readThrough, List<ReadingSession> sessions, TrackingMode mode)
    {
        var oldMode = readThrough.TrackingMode;
        readThrough.StartPosition = Convert(readThrough.StartPosition);
        foreach (var session in sessions)
            session.EndPosition = Convert(session.EndPosition);
        readThrough.TrackingMode = mode;

        double Convert(double position)
        {
            // Keep "finished" exactly finished, whichever unit it is expressed in.
            var end = BookMath.EndPosition(to, mode);
            if (position >= BookMath.EndPosition(from, oldMode))
                return end;

            var converted = mode == TrackingMode.Percent
                ? BookMath.FromPages(from, mode, position)
                : Math.Round(BookMath.ToPages(to, oldMode, position));
            return Math.Min(converted, end);
        }
    }

    private Task ChangeAsync(int readThroughId, Action<SQLiteConnection, ReadThrough> change) =>
        WriteAsync(c =>
        {
            var readThrough = c.Find<ReadThrough>(readThroughId)
                ?? throw new TrackerException("That book no longer exists.");
            change(c, readThrough);
            c.Update(readThrough);
        });

    private async Task WriteAsync(Action<SQLiteConnection> write)
    {
        var db = await database.GetConnectionAsync().ConfigureAwait(false);
        await db.RunInTransactionAsync(write).ConfigureAwait(false);
        Changed?.Invoke();
    }

    private static (Book Book, ReadThrough ReadThrough, List<ReadingSession> Sessions) Load(
        SQLiteConnection c, int readThroughId)
    {
        var readThrough = c.Find<ReadThrough>(readThroughId)
            ?? throw new TrackerException("That book no longer exists.");
        return (c.Get<Book>(readThrough.BookId), readThrough, SessionsOf(c, readThroughId));
    }

    private static List<ReadingSession> SessionsOf(SQLiteConnection c, int readThroughId) =>
        c.Table<ReadingSession>().Where(s => s.ReadThroughId == readThroughId).ToList();

    private static DateTime ToDateTime(DateOnly day) => day.ToDateTime(TimeOnly.MinValue);

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new TrackerException(message);
    }

    private static void Clean(Book book)
    {
        book.Title = book.Title.Trim();
        book.Authors = book.Authors.Trim();
        book.Isbn = string.IsNullOrWhiteSpace(book.Isbn) ? null : book.Isbn.Replace("-", "").Replace(" ", "");
        book.SeriesName = string.IsNullOrWhiteSpace(book.SeriesName) ? null : book.SeriesName.Trim();

        Require(book.Title.Length > 0, "Give the book a title.");
        Require(book.TotalPages > 0, "Enter how many pages the book has.");
        Require(book.TotalPages <= 50_000, "A book can have at most 50,000 pages. Check the page count.");
        Require(book.LastReadingPage is null || (book.LastReadingPage > 0 && book.LastReadingPage <= book.TotalPages),
            "The last reading page must be within the book's page count.");
        Require(book.WordsPerPage is null or (> 0 and <= 5000), "Words per page must be between 1 and 5000.");
        Require(book.TotalWords is null or (> 0 and <= 50_000_000), "That word count doesn't look right.");
        Require(book.SeriesNumber is null || book.SeriesName is not null, "Name the series this book's number belongs to.");
        Require(book.SeriesNumber is null or (>= 0 and <= 10_000), "The number in the series must be between 0 and 10,000.");
    }
}
