using LastPageBy.Core.Predictions;

namespace LastPageBy.Core.Statistics;

/// <summary>Wording for streaks and goals, shared by every screen that shows them.</summary>
public static class GoalText
{
    public static string Streak(Streak streak) =>
        streak.Current > 0 ? $"{streak.Current:N0}-day streak" : "No streak yet";

    public static string StreakHint(Streak streak) => streak switch
    {
        { Current: > 0, HasReadToday: false } => "Read today to keep it going",
        { Current: 0 } => streak.Longest > 0 ? $"Your longest is {PredictionText.Count(streak.Longest, "day")}" : "Read today to start one",
        _ when streak.Current == streak.Longest => "Your longest so far",
        _ => $"Your longest is {PredictionText.Count(streak.Longest, "day")}",
    };

    public static string YearHint(YearGoal goal) => goal switch
    {
        _ when goal.Finished >= goal.Goal => "Goal reached",
        { Ahead: 0 } => "On schedule",
        { Ahead: > 0 } => $"{PredictionText.Count(goal.Ahead, "book")} ahead",
        _ => $"{PredictionText.Count(-goal.Ahead, "book")} behind",
    };
}
