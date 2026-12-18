namespace LastPageBy.Core.Progress;

public static class ReadingDay
{
    /// <summary>The day a moment counts towards, given the hour at which a reading day ends.</summary>
    public static DateOnly Of(DateTime local, int dayEndHour) =>
        DateOnly.FromDateTime(local.AddHours(-dayEndHour));
}
