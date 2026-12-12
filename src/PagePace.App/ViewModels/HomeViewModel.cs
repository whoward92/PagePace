using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PagePace.App.Services;
using PagePace.Core.Data;
using PagePace.Core.Models;
using PagePace.Core.Predictions;
using PagePace.Core.Tracking;

namespace PagePace.App.ViewModels;

public sealed partial class HomeViewModel(
    TrackerService tracker, ProgressLogger progress, AppPaths paths, IDialogs dialogs, ILogger<HomeViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable, ITicking
{
    public ObservableCollection<CurrentBookRow> Books { get; } = [];

    [ObservableProperty]
    public partial string TodayPages { get; set; } = "0";

    [ObservableProperty]
    public partial string TodayWords { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WeekPages { get; set; } = "0";

    [ObservableProperty]
    public partial string WeekWords { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    public Task LoadAsync() => RunAsync(ReloadAsync);

    [RelayCommand]
    private static Task AddBookAsync() => Routes.ToFindBookAsync();

    [RelayCommand]
    private static Task OpenSettingsAsync() => Routes.ToSettingsAsync();

    private async Task ReloadAsync()
    {
        var library = await tracker.GetLibraryAsync();
        var today = library.Totals(library.Today, library.Today);
        var week = library.Totals(library.Today.AddDays(-6), library.Today);
        TodayPages = $"{today.Pages:N0}";
        TodayWords = Display.Words(today.Words);
        WeekPages = $"{week.Pages:N0}";
        WeekWords = Display.Words(week.Words);

        var timed = library.TimedBook;
        Books.Clear();
        foreach (var book in library.Books
                     .Where(b => b.Status == ReadingStatus.Reading)
                     .OrderByDescending(b => b == timed)
                     .ThenByDescending(Display.LastActive))
        {
            Books.Add(new CurrentBookRow(
                book,
                library.Today,
                paths.CoverPath(book.Book.CoverFile),
                book == timed ? library.Timer : null,
                library.Timer is null,
                LogAsync,
                PauseAsync,
                StartTimerAsync));
        }

        IsEmpty = Books.Count == 0;
        Tick();
    }

    public void Tick()
    {
        foreach (var row in Books)
            row.Tick(tracker.NowUtc);
    }

    private Task StartTimerAsync(CurrentBookRow row) => RunAsync(async () =>
    {
        await tracker.StartTimerAsync(row.View.Current.ReadThrough.Id);
        await Routes.ToTimerAsync();
    });

    private Task LogAsync(CurrentBookRow row) => RunAsync(async () =>
    {
        if (await progress.LogAsync(row.View, row.NewPosition))
            await ReloadAsync();
    });

    private Task PauseAsync(CurrentBookRow row) => RunAsync(async () =>
    {
        await tracker.PauseAsync(row.View.Current.ReadThrough.Id);
        await ReloadAsync();
    });
}

public sealed partial class CurrentBookRow(
    BookView view,
    DateOnly today,
    string? coverPath,
    ActiveTimer? timer,
    bool canStartTimer,
    Func<CurrentBookRow, Task> log,
    Func<CurrentBookRow, Task> pause,
    Func<CurrentBookRow, Task> startTimer) : ObservableObject
{
    public BookView View => view;

    public string Title => view.Book.Title;

    public string Authors => view.Book.Authors;

    public string? CoverPath => coverPath;

    public double Fraction => view.Current.Timeline.Fraction;

    public string Position => Display.Position(view);

    public string Headline => PredictionText.Headline(view.Current.Prediction!, today);

    public string Detail => PredictionText.Detail(view.Current.Prediction!, today);

    public bool HasDetail => Detail.Length > 0;

    public bool IsStalled => view.Current.Prediction!.Kind == PredictionKind.Stalled;

    public string Placeholder => view.Current.ReadThrough.TrackingMode == TrackingMode.Percent ? "Now at %" : "Now on page";

    public bool IsTimed => timer is not null;

    /// <summary>While timed, progress is logged by stopping the timer, so its pages and minutes stay together.</summary>
    public bool CanLog => timer is null;

    public bool CanStartTimer => canStartTimer;

    [ObservableProperty]
    public partial string TimerText { get; set; } = string.Empty;

    public void Tick(DateTime nowUtc)
    {
        if (timer is not null)
            TimerText = Display.Timer(timer, nowUtc);
    }

    [RelayCommand]
    private Task StartTimerAsync() => startTimer(this);

    [RelayCommand]
    private static Task OpenTimerAsync() => Routes.ToTimerAsync();

    [ObservableProperty]
    public partial string NewPosition { get; set; } = string.Empty;

    [RelayCommand]
    private Task UpdateAsync() => log(this);

    [RelayCommand]
    private Task PauseAsync() => pause(this);

    [RelayCommand]
    private Task OpenAsync() => Routes.ToBookAsync(view.Book.Id);
}
