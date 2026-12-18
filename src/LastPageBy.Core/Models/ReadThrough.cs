using SQLite;

namespace LastPageBy.Core.Models;

/// <summary>One reading of a book. Re-reading adds another, so earlier history is kept.</summary>
public sealed class ReadThrough
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    [Indexed]
    public int BookId { get; set; }

    public ReadingStatus Status { get; set; }

    public TrackingMode TrackingMode { get; set; }

    /// <summary>
    /// Position when tracking began, in this read-through's own unit (page or percent).
    /// Counts towards progress but never as pages read on a day.
    /// </summary>
    public double StartPosition { get; set; }

    /// <summary>Local moment tracking began in the app. Days before this say nothing about pace.</summary>
    public DateTime TrackedFromLocal { get; set; }

    /// <summary>Reading day the book was started, which may be before the app knew about it.</summary>
    public DateTime? StartedOn { get; set; }

    public DateTime? FinishedOn { get; set; }

    public int? Rating { get; set; }

    public string? Review { get; set; }

    /// <summary>Place among the books waiting to be read, lowest first. Means nothing once started.</summary>
    public int QueueOrder { get; set; }

    /// <summary>Reading day the reader wants to finish by.</summary>
    public DateTime? FinishBy { get; set; }

    /// <summary>Came from another app's export, so nothing is known about which days it was read on.</summary>
    public bool IsImported { get; set; }

    public DateTime CreatedUtc { get; set; }

    /// <summary>
    /// Brought in part way through, from an app that does not say how far. Until the reader says,
    /// pages before the first entry must not pass for reading done that day.
    /// </summary>
    public bool IsPlaceUnknown(int entries) =>
        IsImported && entries == 0 && StartPosition == 0 && Status is ReadingStatus.Reading or ReadingStatus.Paused;
}
