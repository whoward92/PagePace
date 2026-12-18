using System.Globalization;

namespace LastPageBy.Core.Predictions;

/// <summary>Plain-language wording for a prediction.</summary>
public static class PredictionText
{
    private const int FarAwayDays = 365;

    public static string Headline(Prediction prediction, DateOnly today) => prediction.Kind switch
    {
        PredictionKind.Done => "You've reached the end",
        PredictionKind.NotEnoughData => "Log a few days to see a finish date",
        PredictionKind.Stalled => "Nothing read for two weeks",
        _ when IsFarAway(prediction, today) => "More than a year to go at this pace",
        _ => $"Finish around {Day(prediction.Likely!.Value, today)}",
    };

    public static string Detail(Prediction prediction, DateOnly today)
    {
        var parts = new List<string>();
        if (prediction.Kind == PredictionKind.Estimate)
        {
            if (!IsFarAway(prediction, today) && prediction.Earliest != prediction.Latest)
            {
                var latest = prediction.Latest!.Value.DayNumber - today.DayNumber > FarAwayDays
                    ? "over a year away"
                    : Day(prediction.Latest.Value, today);
                parts.Add($"{Capitalise(Day(prediction.Earliest!.Value, today))} to {latest}");
            }

            parts.Add(prediction.PagesPerDay < 1
                ? "under 1 page a day"
                : $"{Count(prediction.PagesPerDay, "page")} a day");
        }

        if (prediction.HoursLeft is { } hours)
            parts.Add($"about {Duration(hours)} left");

        return string.Join(" · ", parts);
    }

    public static string FinishBy(FinishByPlan plan, DateOnly today)
    {
        if (plan.PagesPerDay is not { } pages)
            return $"Your finish-by date, {Day(plan.Date, today)}, has passed";
        if (plan.Date == today)
            return $"{Count(pages, "page")} left to finish today, as planned";

        return $"{Count(pages, "page")} a day to finish by {Day(plan.Date, today)}" + (plan.IsOnTrack ? " · on track" : string.Empty);
    }

    /// <summary>Months only: a date would claim more than anyone can know this far ahead.</summary>
    public static string Slot(QueueSlot slot, DateOnly today)
    {
        var finish = Month(slot.Finish, slot.Finish.Year != today.Year);
        if (slot.Start.Year == slot.Finish.Year && slot.Start.Month == slot.Finish.Month)
            return slot.Start.Year == today.Year && slot.Start.Month == today.Month ? Capitalise(finish) : $"Around {finish}";

        // One year is enough when both months fall in it.
        return $"{Capitalise(Month(slot.Start, slot.Start.Year != today.Year && slot.Start.Year != slot.Finish.Year))} to {finish}";

        string Month(DateOnly day, bool withYear) => day.Year == today.Year && day.Month == today.Month
            ? "this month"
            : day.ToString(withYear ? "MMMM yyyy" : "MMMM", CultureInfo.CurrentCulture);
    }

    public static string Count(double value, string unit)
    {
        var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        return $"{rounded.ToString("N0", CultureInfo.CurrentCulture)} {unit}{(rounded == 1 ? "" : "s")}";
    }

    public static string Duration(double hours)
    {
        var minutes = (int)Math.Max(1, Math.Round(hours * 60));
        if (minutes < 60)
            return $"{minutes} min";

        // Past ten hours the minutes are noise.
        return minutes < 600 && minutes % 60 != 0 ? $"{minutes / 60} h {minutes % 60} min" : $"{Math.Round(minutes / 60.0)} h";
    }

    private static bool IsFarAway(Prediction prediction, DateOnly today) =>
        prediction.Likely!.Value.DayNumber - today.DayNumber > FarAwayDays;

    private static string Day(DateOnly day, DateOnly today) => (day.DayNumber - today.DayNumber) switch
    {
        0 => "today",
        1 => "tomorrow",
        _ => day.ToString(day.Year == today.Year ? "d MMM" : "d MMM yyyy", CultureInfo.CurrentCulture),
    };

    public static string Capitalise(string text) => char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
}
