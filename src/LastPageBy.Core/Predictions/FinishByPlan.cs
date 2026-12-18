using LastPageBy.Core.Progress;

namespace LastPageBy.Core.Predictions;

/// <summary>What it takes to finish a book by a chosen day.</summary>
/// <param name="PagesPerDay">Whole pages needed each day, or null once the day has passed.</param>
public sealed record FinishByPlan(DateOnly Date, int? PagesPerDay, bool IsOnTrack)
{
    /// <summary>Null when there is nothing left to read.</summary>
    public static FinishByPlan? For(Timeline timeline, Prediction? prediction, DateOnly date, DateOnly today)
    {
        if (timeline.RemainingPages <= 0)
            return null;
        if (date < today)
            return new FinishByPlan(date, null, false);

        // Today's pages are added back, so the target stays put during the day instead of shrinking as it is met.
        // On the final day only what is left matters.
        var readToday = date == today ? 0 : timeline.Entries.Where(e => e.Day == today).Sum(e => e.Pages);
        var days = date.DayNumber - today.DayNumber + 1;

        // Rounded up: rounding down would miss the date. The allowance ignores arithmetic dust.
        var needed = (int)Math.Ceiling((timeline.RemainingPages + readToday) / days - 1e-9);
        return new FinishByPlan(date, needed, prediction?.Kind == PredictionKind.Estimate && prediction.Likely <= date);
    }
}
