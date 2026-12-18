namespace LastPageBy.Core.Models;

public sealed record AppSettings
{
    public const int DefaultWordsPerPage = 275;
    public const int DefaultDayEndHour = 3;

    public int WordsPerPage { get; init; } = DefaultWordsPerPage;

    /// <summary>Hour at which a reading day ends. 3 means reading at 1am belongs to the evening before.</summary>
    public int DayEndHour { get; init; } = DefaultDayEndHour;

    /// <summary>Pages to read each day. 0 means no goal.</summary>
    public int DailyPageGoal { get; init; }

    /// <summary>Books to finish each calendar year. 0 means no goal.</summary>
    public int YearlyBookGoal { get; init; }

    /// <summary>When to be reminded on days without reading, to the minute. Null means never.</summary>
    public TimeOnly? ReminderAt { get; init; }
}
