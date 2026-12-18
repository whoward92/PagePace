namespace LastPageBy.Core.Books;

/// <summary>A book from the online catalogue, ready to fill in the add form.</summary>
public sealed record FoundBook
{
    public required string Title { get; init; }

    public string Authors { get; init; } = string.Empty;

    public string? Isbn { get; init; }

    public int? Pages { get; init; }

    /// <summary>The page count is typical of all editions, not read from the reader's own one.</summary>
    public bool IsPageCountEstimated { get; init; }

    public int? FirstPublished { get; init; }

    public int? CoverId { get; init; }

    /// <summary>Identifies the work across its editions, so a book already in the library can be spotted.</summary>
    public string? WorkKey { get; init; }
}
