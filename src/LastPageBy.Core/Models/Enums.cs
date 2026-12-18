namespace LastPageBy.Core.Models;

// Stored as integers. Never renumber: existing databases depend on these values.

public enum ReadingStatus
{
    WantToRead = 0,
    Reading = 1,
    Paused = 2,
    Finished = 3,
    Abandoned = 4,
}

public enum TrackingMode
{
    Page = 0,
    Percent = 1,
}

public enum SessionKind
{
    Reading = 0,

    /// <summary>The reader went back to an earlier position. Moves the bookmark, counts no pages.</summary>
    MovedBack = 1,
}

public enum NoteKind
{
    Note = 0,
    Quote = 1,
}
