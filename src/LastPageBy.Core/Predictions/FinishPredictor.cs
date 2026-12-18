namespace LastPageBy.Core.Predictions;

public enum PredictionKind
{
    /// <summary>Nothing left to read.</summary>
    Done,
    NotEnoughData,

    /// <summary>Nothing read for <see cref="FinishPredictor.StalledAfterDays"/> days.</summary>
    Stalled,
    Estimate,
}

public sealed record Prediction(
    PredictionKind Kind,
    double PagesPerDay = 0,
    DateOnly? Likely = null,
    DateOnly? Earliest = null,
    DateOnly? Latest = null,
    double? HoursLeft = null);

public sealed record PredictionInput
{
    public required double RemainingPages { get; init; }

    /// <summary>Pages read in this book per reading day. Missing days count as zero.</summary>
    public required IReadOnlyDictionary<DateOnly, double> PagesByDay { get; init; }

    /// <summary>First day whose silence means "didn't read" rather than "wasn't tracking".</summary>
    public required DateOnly TrackedFrom { get; init; }

    public required DateOnly Today { get; init; }

    /// <summary>
    /// What this book would get from the reader's usual pace, shared with the other books in
    /// progress. Null when there is no history to go on.
    /// </summary>
    public double? UsualPagesPerDay { get; init; }

    public double? PagesPerHour { get; init; }
}

public static class FinishPredictor
{
    public const int WindowDays = 14;
    public const int StalledAfterDays = 14;

    private const double HalfLifeDays = 5;

    /// <summary>How many days of evidence the usual pace is worth on a brand new book.</summary>
    private const double UsualPaceWeight = 3;

    private const double MinimumMargin = 0.15;

    // Beyond this a date is noise, and adding it to today could overflow.
    private const double MaxDays = 3650;

    public static Prediction Predict(PredictionInput input)
    {
        if (input.RemainingPages <= 0)
            return new Prediction(PredictionKind.Done);

        double? hoursLeft = input.PagesPerHour > 0 ? input.RemainingPages / input.PagesPerHour : null;

        var lastActive = input.PagesByDay.Where(d => d.Value > 0).Select(d => d.Key)
            .Append(input.TrackedFrom).Max();
        if (input.Today.DayNumber - lastActive.DayNumber >= StalledAfterDays)
            return new Prediction(PredictionKind.Stalled, HoursLeft: hoursLeft);

        // An unread today is unfinished, not a zero, so it only joins the window once something is logged.
        var readToday = input.PagesByDay.GetValueOrDefault(input.Today) > 0;
        var lastDay = readToday ? input.Today : input.Today.AddDays(-1);
        var windowStart = lastDay.AddDays(1 - WindowDays);
        if (input.TrackedFrom > windowStart)
            windowStart = input.TrackedFrom;
        var days = Math.Max(0, lastDay.DayNumber - windowStart.DayNumber + 1);

        if (days < 2 && input.UsualPagesPerDay is not > 0)
            return new Prediction(PredictionKind.NotEnoughData, HoursLeft: hoursLeft);

        double weightSum = 0, weightSquares = 0, pagesSum = 0;
        for (var day = windowStart; day <= lastDay; day = day.AddDays(1))
        {
            var weight = Weight(lastDay, day);
            weightSum += weight;
            weightSquares += weight * weight;
            pagesSum += weight * input.PagesByDay.GetValueOrDefault(day);
        }

        // The usual pace steadies a new book's first days and fades out as its own window fills.
        var usualWeight = input.UsualPagesPerDay > 0
            ? UsualPaceWeight * (1 - (double)days / WindowDays)
            : 0;
        var pace = weightSum + usualWeight > 0
            ? (pagesSum + usualWeight * (input.UsualPagesPerDay ?? 0)) / (weightSum + usualWeight)
            : 0;
        if (pace <= 0)
            return new Prediction(PredictionKind.NotEnoughData, HoursLeft: hoursLeft);

        double standardError = 0;
        if (weightSum > 0)
        {
            var mean = pagesSum / weightSum;
            double variance = 0;
            for (var day = windowStart; day <= lastDay; day = day.AddDays(1))
            {
                var difference = input.PagesByDay.GetValueOrDefault(day) - mean;
                variance += Weight(lastDay, day) * difference * difference;
            }

            standardError = Math.Sqrt(variance / weightSum * (weightSquares / (weightSum * weightSum)));
        }

        // A few days can agree by luck, so the floor is wider while there are few of them.
        var floor = Math.Max(MinimumMargin, 0.5 / Math.Sqrt(Math.Max(1, days)));
        var margin = Math.Max(standardError, pace * floor);

        // While today is unread it can still be read on, so it is the first day of the countdown.
        var countFrom = readToday ? input.Today : input.Today.AddDays(-1);

        return new Prediction(
            PredictionKind.Estimate,
            pace,
            Likely: FinishAt(pace),
            Earliest: FinishAt(pace + margin),
            Latest: FinishAt(Math.Max(pace - margin, pace / 4)),
            hoursLeft);

        // The tiny allowance stops rounding error turning exactly 5 days into 6.
        DateOnly FinishAt(double pagesPerDay) =>
            countFrom.AddDays((int)Math.Min(MaxDays, Math.Ceiling(input.RemainingPages / pagesPerDay - 1e-9)));
    }

    private static double Weight(DateOnly newest, DateOnly day) =>
        Math.Pow(0.5, (newest.DayNumber - day.DayNumber) / HalfLifeDays);
}
