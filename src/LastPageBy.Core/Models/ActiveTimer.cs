using SQLite;

namespace LastPageBy.Core.Models;

/// <summary>
/// The one reading timer. Holds moments rather than a running count, so it keeps time while the app is closed.
/// </summary>
public sealed class ActiveTimer
{
    /// <summary>Past this the reader has probably forgotten it, so they are asked how long they really read.</summary>
    public static readonly TimeSpan ForgottenAfter = TimeSpan.FromHours(3);

    /// <summary>Always 1: the table can hold a single row.</summary>
    [PrimaryKey]
    public int Id { get; set; } = 1;

    public int ReadThroughId { get; set; }

    /// <summary>When the current stretch began, or null while paused.</summary>
    public DateTime? RunningSinceUtc { get; set; }

    /// <summary>When it was last paused.</summary>
    public DateTime? PausedUtc { get; set; }

    /// <summary>Time from stretches before the current one.</summary>
    public int EarlierSeconds { get; set; }

    [Ignore]
    public bool IsPaused => RunningSinceUtc is null;

    public TimeSpan Elapsed(DateTime nowUtc)
    {
        var current = RunningSinceUtc is { } since ? nowUtc - since : TimeSpan.Zero;

        // Negative only if the device's clock was turned back.
        return TimeSpan.FromSeconds(EarlierSeconds) + (current > TimeSpan.Zero ? current : TimeSpan.Zero);
    }

    public bool IsForgotten(DateTime nowUtc) => Elapsed(nowUtc) > ForgottenAfter;
}
