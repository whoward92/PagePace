namespace LastPageBy.Core.Predictions;

/// <summary>When a waiting book's turn would come.</summary>
public sealed record QueueSlot(DateOnly Start, DateOnly Finish);

/// <summary>Rough dates for books not yet started: current books first, then one after another at the usual pace.</summary>
public static class QueuePredictor
{
    /// <summary>Beyond this the answer is "years away", not a month.</summary>
    public const int FurthestDays = 5 * 365;

    /// <summary>One slot per waiting book, in order. Null when it is too far off, or there is no pace to go on.</summary>
    public static IReadOnlyList<QueueSlot?> Predict(
        double pagesLeftInCurrentBooks, IReadOnlyList<double> waitingPages, double? pagesPerDay, DateOnly today)
    {
        if (pagesPerDay is not > 0)
            return waitingPages.Select(_ => (QueueSlot?)null).ToList();

        var slots = new List<QueueSlot?>();
        var before = pagesLeftInCurrentBooks;
        foreach (var pages in waitingPages)
        {
            var start = before / pagesPerDay.Value;
            before += pages;
            var finish = before / pagesPerDay.Value;
            slots.Add(finish > FurthestDays
                ? null
                : new QueueSlot(today.AddDays((int)start), today.AddDays(Math.Max((int)start, (int)Math.Ceiling(finish - 1e-9) - 1))));
        }

        return slots;
    }
}
