using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Progress;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class TimerViewModel(
    TrackerService tracker, ProgressLogger progress, AppPaths paths, IDialogs dialogs, ILogger<TimerViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable, ITicking
{
    private BookView? _view;
    private ActiveTimer? _timer;

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? CoverPath { get; set; }

    [ObservableProperty]
    public partial string Clock { get; set; } = "0:00";

    [ObservableProperty]
    public partial string PauseText { get; set; } = "Pause";

    [ObservableProperty]
    public partial string PositionLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Position { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MinutesLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Minutes { get; set; } = string.Empty;

    public Task LoadAsync() => RunAsync(ReloadAsync);

    private async Task ReloadAsync()
    {
        var library = await tracker.GetLibraryAsync();
        _timer = library.Timer;
        _view = library.TimedBook;
        if (_timer is not { } timer || _view is not { } view)
        {
            await Routes.BackAsync();
            return;
        }

        var mode = view.Current.ReadThrough.TrackingMode;
        Title = view.Book.Title;
        CoverPath = paths.CoverPath(view.Book.CoverFile);
        PositionLabel = (mode == TrackingMode.Percent ? "Percent you got to" : "Page you got to") +
            $" (you were at {Timeline.Describe(view.Current.Timeline.CurrentPosition, mode)})";
        PauseText = timer.IsPaused ? "Carry on" : "Pause";
        Tick();
    }

    public void Tick()
    {
        if (_timer is not { } timer)
            return;

        var elapsed = timer.Elapsed(tracker.NowUtc);
        Clock = elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours}:{elapsed:mm\\:ss}"
            : $"{(int)elapsed.TotalMinutes}:{elapsed:ss}";
        MinutesLabel = timer.IsForgotten(tracker.NowUtc)
            ? $"The timer ran for {PredictionText.Duration(elapsed.TotalHours)}. How many minutes did you really read?"
            : "Minutes, only if the timer is wrong";
    }

    [RelayCommand]
    private Task PauseOrResumeAsync() => RunAsync(async () =>
    {
        if (_timer is not { } timer)
            return;

        await (timer.IsPaused ? tracker.ResumeTimerAsync() : tracker.PauseTimerAsync());
        await ReloadAsync();
    });

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (_view is not { } view)
            return;

        var mode = view.Current.ReadThrough.TrackingMode;
        var position = ProgressLogger.ParsePosition(Position, mode);
        var current = view.Current.Timeline.CurrentPosition;
        if (position < current)
        {
            if (await Dialogs.ConfirmAsync(
                    "Went back?",
                    $"You were at {Timeline.Describe(current, mode)}. Your place can move back to " +
                    $"{Timeline.Describe(position, mode)}, but this time won't count towards your reading speed.",
                    "Move back"))
            {
                await tracker.StopTimerMovingBackAsync(position);
                await Routes.BackAsync();
            }

            return;
        }

        await tracker.StopTimerAsync(position, ReadMinutes());
        if (await progress.IsFinishedAsync(view, position))
            await Routes.ReplaceWithFinishAsync(view.Book.Id);
        else
            await Routes.BackAsync();
    });

    [RelayCommand]
    private Task DiscardAsync() => RunAsync(async () =>
    {
        if (!await Dialogs.ConfirmAsync("Discard this time?", "Nothing will be logged for this session.", "Discard"))
            return;

        await tracker.DiscardTimerAsync();
        await Routes.BackAsync();
    });

    private TimeSpan? ReadMinutes()
    {
        if (string.IsNullOrWhiteSpace(Minutes))
            return null;

        return int.TryParse(Minutes, NumberStyles.None, CultureInfo.CurrentCulture, out var minutes) && minutes is > 0 and <= 24 * 60
            ? TimeSpan.FromMinutes(minutes)
            : throw new TrackerException("Enter reading time in whole minutes, up to 24 hours.");
    }
}
