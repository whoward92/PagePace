using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Controls;
using LastPageBy.App.Services;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Statistics;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class StatsViewModel(TrackerService tracker, IDialogs dialogs, ILogger<StatsViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable
{
    private const int Days = 30;
    private const int Weeks = 12;
    private const int Months = 12;
    private const int HeatmapWeeks = 53;

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial bool HasReading { get; set; }

    [ObservableProperty]
    public partial string StreakText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StreakHint { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string YearBooks { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string YearHint { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AllTimePages { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AllTimeWords { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Speed { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SpeedHint { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ChartData? PagesChart { get; set; }

    [ObservableProperty]
    public partial string PagesSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<HeatmapDay>? Heatmap { get; set; }

    [ObservableProperty]
    public partial ChartData? SpeedChart { get; set; }

    [ObservableProperty]
    public partial bool HasSpeed { get; set; }

    [ObservableProperty]
    public partial string SpeedSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ChartData? BooksChart { get; set; }

    [ObservableProperty]
    public partial bool HasBooks { get; set; }

    [ObservableProperty]
    public partial string BooksSummary { get; set; } = string.Empty;

    public Task LoadAsync() => RunAsync(async () =>
    {
        var library = await tracker.GetLibraryAsync();
        var stats = new ReadingStats(library);
        var allTime = library.AllTime();

        HasReading = allTime.Pages > 0 || stats.BooksFinished > 0;
        IsEmpty = !HasReading;
        if (IsEmpty)
            return;

        ShowNumbers(stats, allTime);
        ShowPages(stats, library.Settings.DailyPageGoal);
        ShowSpeed(stats);
        ShowBooks(stats);
        Heatmap = stats.Heatmap(HeatmapWeeks);
    });

    [RelayCommand]
    private static Task AddBookAsync() => Routes.ToFindBookAsync();

    private void ShowNumbers(ReadingStats stats, PeriodTotals allTime)
    {
        var streak = stats.Streak();
        StreakText = PredictionText.Count(streak.Current, "day");
        StreakHint = GoalText.StreakHint(streak);

        YearBooks = PredictionText.Count(stats.BooksFinishedThisYear, "book");
        YearHint = stats.YearGoal() is { } goal
            ? $"Goal {goal.Goal:N0} · {GoalText.YearHint(goal)}"
            : $"{PredictionText.Count(stats.BooksFinished, "book")} in all";

        AllTimePages = PredictionText.Count(allTime.Pages, "page");
        AllTimeWords = Display.Words(allTime.Words);

        Speed = stats.PagesPerHour is { } speed ? $"{speed:N0} an hour" : "Not timed";
        SpeedHint = stats.PagesPerHour is null
            ? "Use the timer to see it"
            : $"Pages, from {PredictionText.Duration(stats.HoursTimed)} timed";
    }

    private void ShowPages(ReadingStats stats, int goal)
    {
        var days = stats.RecentDays(Days);
        PagesChart = new ChartData(
            ChartKind.Columns,
            days.Select(d => new ChartPoint(
                $"{d.Day:d MMM}", $"{d.Day:ddd d MMM}", d.Pages, PredictionText.Count(d.Pages, "page"))).ToList(),
            LabelEvery: 7,
            Goal: goal > 0 ? goal : null);

        var best = days.MaxBy(d => d.Pages)!;
        PagesSummary = best.Pages > 0
            ? $"{PredictionText.Count(days.Sum(d => d.Pages), "page")} in {Days} days. Most in a day: {best.Pages:N0}, on {best.Day:d MMM}."
            : $"Nothing read in the last {Days} days.";
        if (goal > 0)
            PagesSummary += $" The dashed line is your goal of {goal:N0}, reached on {PredictionText.Count(days.Count(d => d.Pages >= goal), "day")}.";
    }

    private void ShowSpeed(ReadingStats stats)
    {
        var weeks = stats.WeeklySpeed(Weeks);
        SpeedChart = new ChartData(
            ChartKind.Line,
            weeks.Select(w => new ChartPoint(
                $"{w.Monday:d MMM}",
                $"Week of {w.Monday:d MMM}",
                w.PagesPerHour,
                w.PagesPerHour is { } speed ? $"{PredictionText.Count(speed, "page")} an hour" : "nothing timed")).ToList(),
            LabelEvery: 3);

        var latest = weeks.LastOrDefault(w => w.PagesPerHour is not null);
        HasSpeed = latest is not null;
        SpeedSummary = latest is null
            ? $"No timed reading in the last {Weeks} weeks. Start the timer when you read to see your speed here."
            : $"Week of {latest.Monday:d MMM}: {PredictionText.Count(latest.PagesPerHour!.Value, "page")} an hour. Counts timed reading only.";
    }

    private void ShowBooks(ReadingStats stats)
    {
        var months = stats.MonthlyBooks(Months);
        var total = months.Sum(m => m.Books);
        HasBooks = total > 0;
        BooksChart = new ChartData(
            ChartKind.Columns,
            months.Select(m => new ChartPoint(
                $"{m.FirstDay:MMM}", $"{m.FirstDay:MMMM yyyy}", m.Books, PredictionText.Count(m.Books, "book"))).ToList(),
            LabelEvery: 2);
        BooksSummary = HasBooks
            ? $"{PredictionText.Count(total, "book")} finished in the last {Months} months."
            : $"No books finished in the last {Months} months.";
    }
}
