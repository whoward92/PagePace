using LastPageBy.Core.Models;
using LastPageBy.Core.Progress;
using SQLite;

namespace LastPageBy.Core.Tracking;

// The reading timer. One at a time, and a book being timed cannot be paused, finished or abandoned until it stops.
public sealed partial class TrackerService
{
    /// <summary>A shorter session says nothing useful about reading speed.</summary>
    private const int ShortestUsefulSeconds = 60;

    public Task StartTimerAsync(int readThroughId) => WriteAsync(c =>
    {
        var (book, readThrough, _) = Load(c, readThroughId);
        Require(readThrough.Status == ReadingStatus.Reading, "Start or resume this book before timing it.");

        if (c.Table<ActiveTimer>().FirstOrDefault() is { } running)
        {
            var other = c.Get<Book>(c.Get<ReadThrough>(running.ReadThroughId).BookId);
            throw new TrackerException(other.Id == book.Id
                ? "You're already timing this book."
                : $"You're already timing {other.Title}. Stop that timer first.");
        }

        c.Insert(new ActiveTimer { ReadThroughId = readThroughId, RunningSinceUtc = UtcNow });
    });

    public Task PauseTimerAsync() => WriteAsync(c =>
    {
        var timer = RunningTimer(c);
        if (timer.IsPaused)
            return;

        timer.EarlierSeconds = (int)timer.Elapsed(UtcNow).TotalSeconds;
        timer.RunningSinceUtc = null;
        timer.PausedUtc = UtcNow;
        c.Update(timer);
    });

    public Task ResumeTimerAsync() => WriteAsync(c =>
    {
        var timer = RunningTimer(c);
        if (!timer.IsPaused)
            return;

        timer.RunningSinceUtc = UtcNow;
        timer.PausedUtc = null;
        c.Update(timer);
    });

    public Task DiscardTimerAsync() => WriteAsync(c => c.DeleteAll<ActiveTimer>());

    /// <summary>Stops the timer and logs where the reader got to.</summary>
    /// <param name="position">Must be further on than the last entry.</param>
    /// <param name="readFor">The reader's own figure, or null to trust the timer.</param>
    public Task StopTimerAsync(double position, TimeSpan? readFor = null) => WriteAsync(c =>
    {
        var timer = RunningTimer(c);
        var (book, readThrough, sessions) = Load(c, timer.ReadThroughId);
        var last = Timeline.InOrder(sessions).LastOrDefault();
        var current = last?.EndPosition ?? readThrough.StartPosition;
        Require(position > current,
            $"You were already at {Timeline.Describe(current, readThrough.TrackingMode)}. " +
            "Enter how far you got, or discard this time.");

        var now = UtcNow;
        Require(readFor is not null || !timer.IsForgotten(now), "Enter how long you really read.");
        Require(readFor is null || (readFor > TimeSpan.Zero && readFor <= TimeSpan.FromHours(24)),
            "Reading time must be between 1 minute and 24 hours.");

        var duration = readFor ?? timer.Elapsed(now);
        var ended = EndOfReading(timer, duration, now);

        // An entry added by hand while the timer ran can be later than that. Then "now" is the only moment that fits.
        if (last is not null && ended < last.LoggedUtc)
            ended = now;

        var seconds = (int)duration.TotalSeconds;
        AddValidated(c, book, readThrough, sessions, new ReadingSession
        {
            ReadThroughId = readThrough.Id,
            LoggedLocal = DateTime.SpecifyKind(
                TimeZoneInfo.ConvertTimeFromUtc(ended, clock.LocalTimeZone), DateTimeKind.Unspecified),
            LoggedUtc = ended,
            EndPosition = position,
            DurationSeconds = seconds >= ShortestUsefulSeconds ? seconds : null,
        });
        c.DeleteAll<ActiveTimer>();
    });

    /// <summary>The reader ended up before where they were. Moves the bookmark and drops the time.</summary>
    public Task StopTimerMovingBackAsync(double position) => WriteAsync(c =>
    {
        var (book, readThrough, sessions) = Load(c, RunningTimer(c).ReadThroughId);
        var session = NewSessionNow(readThrough.Id);
        session.EndPosition = position;
        session.Kind = SessionKind.MovedBack;
        AddValidated(c, book, readThrough, sessions, session);
        c.DeleteAll<ActiveTimer>();
    });

    /// <summary>
    /// When reading really stopped. A timer left running overnight, or paused at bedtime and logged in the
    /// morning, still belongs to the evening it was used.
    /// </summary>
    private static DateTime EndOfReading(ActiveTimer timer, TimeSpan duration, DateTime now)
    {
        if (timer.RunningSinceUtc is not { } since)
            return Utc(timer.PausedUtc ?? now);

        var inThisStretch = duration - TimeSpan.FromSeconds(timer.EarlierSeconds);
        var ended = Utc(since) + (inThisStretch > TimeSpan.Zero ? inThisStretch : TimeSpan.Zero);
        return ended < now ? ended : now;
    }

    private static DateTime Utc(DateTime stored) => DateTime.SpecifyKind(stored, DateTimeKind.Utc);

    private static ActiveTimer RunningTimer(SQLiteConnection c) =>
        c.Table<ActiveTimer>().FirstOrDefault() ?? throw new TrackerException("The timer isn't running any more.");

    private static void RequireNotTimed(SQLiteConnection c, int readThroughId) =>
        Require(c.Table<ActiveTimer>().FirstOrDefault()?.ReadThroughId != readThroughId,
            "You're timing this book. Stop the timer first.");
}
