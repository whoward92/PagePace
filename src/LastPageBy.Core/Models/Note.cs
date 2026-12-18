using SQLite;

namespace LastPageBy.Core.Models;

/// <summary>Something the reader wrote about a book, or copied out of it.</summary>
public sealed class Note
{
    public const int MaxLength = 20_000;

    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    public int BookId { get; set; }

    public NoteKind Kind { get; set; }

    /// <summary>Where in the book, if the reader said.</summary>
    public double? Position { get; set; }

    /// <summary>
    /// What <see cref="Position"/> is measured in. Kept with the note, so it still reads as it was written
    /// after the book is switched between pages and percent.
    /// </summary>
    public TrackingMode PositionUnit { get; set; }

    public string Text { get; set; } = string.Empty;

    public DateTime CreatedUtc { get; set; }
}
