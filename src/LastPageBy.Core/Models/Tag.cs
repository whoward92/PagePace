using SQLite;

namespace LastPageBy.Core.Models;

/// <summary>The reader's own label. Removed once no book uses it.</summary>
public sealed class Tag
{
    public const int MaxLength = 40;

    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    /// <summary>Unique whatever its capitals.</summary>
    public string Name { get; set; } = string.Empty;
}

public sealed class BookTag
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    public int BookId { get; set; }

    public int TagId { get; set; }
}
