using SQLite;

namespace LastPageBy.Core.Models;

/// <summary>
/// A dated bookmark. Only the end position is stored: pages read are always the difference from
/// the previous session, so editing or deleting any session keeps the whole history consistent.
/// </summary>
public sealed class ReadingSession
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    [Indexed]
    public int ReadThroughId { get; set; }

    /// <summary>Wall-clock time where the reader was. Decides which day the reading belongs to.</summary>
    public DateTime LoggedLocal { get; set; }

    /// <summary>Decides order, so clock changes and time zones cannot reorder history.</summary>
    public DateTime LoggedUtc { get; set; }

    /// <summary>In the read-through's own unit (page or percent).</summary>
    public double EndPosition { get; set; }

    public int? DurationSeconds { get; set; }

    public SessionKind Kind { get; set; }
}
