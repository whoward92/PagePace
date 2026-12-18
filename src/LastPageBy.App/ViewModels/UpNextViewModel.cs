using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class UpNextViewModel(
    TrackerService tracker, AppPaths paths, IDialogs dialogs, ILogger<UpNextViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable
{
    public ObservableCollection<QueueRow> Rows { get; } = [];

    [ObservableProperty]
    public partial bool HasRows { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>Where the rough dates come from.</summary>
    [ObservableProperty]
    public partial string Basis { get; set; } = string.Empty;

    public Task LoadAsync() => RunAsync(async () =>
    {
        var library = await tracker.GetLibraryAsync();
        Rows.Clear();
        foreach (var book in library.Queue())
            Rows.Add(new QueueRow(book.View, paths.CoverPath(book.View.Book.CoverFile), MoveAsync));

        HasRows = Rows.Count > 0;
        IsEmpty = !HasRows;
        ShowDates(library);
    });

    /// <summary>Saves the order the rows are in now. Only their dates are refreshed, so nothing jumps.</summary>
    [RelayCommand]
    private Task SaveOrderAsync() => RunAsync(async () =>
    {
        await tracker.SetQueueOrderAsync(Rows.Select(r => r.ReadThroughId).ToList());
        ShowDates(await tracker.GetLibraryAsync());
    });

    [RelayCommand]
    private static Task AddBookAsync() => Routes.ToFindBookAsync();

    private Task MoveAsync(QueueRow row, int by)
    {
        var from = Rows.IndexOf(row);
        var to = from + by;
        if (IsBusy || from < 0 || to < 0 || to >= Rows.Count)
            return Task.CompletedTask;

        Rows.Move(from, to);
        return SaveOrderAsync();
    }

    private void ShowDates(Library library)
    {
        var slots = library.Queue().ToDictionary(b => b.View.Current.ReadThrough.Id, b => b.Slot);
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            row.Place = $"{i + 1}";
            row.CanMoveUp = i > 0;
            row.CanMoveDown = i < Rows.Count - 1;
            row.When = slots.GetValueOrDefault(row.ReadThroughId) is { } slot ? PredictionText.Slot(slot, library.Today)
                : library.UsualPagesPerDay is null ? string.Empty
                : "More than five years away";
        }

        if (library.UsualPagesPerDay is not { } pace)
        {
            Basis = "Log a few days first, or set a daily goal in Settings, to see roughly when each book's turn comes.";
            return;
        }

        var left = library.Books.Where(b => b.Status == ReadingStatus.Reading).Sum(b => b.Current.Timeline.RemainingPages);
        var after = left > 0 ? $", after the {PredictionText.Count(left, "page")} left in what you're reading" : string.Empty;
        Basis = $"A rough guide from {(library.IsPaceFromGoal ? "your goal of" : "your usual")} {PredictionText.Count(pace, "page")} a day{after}.";
    }
}

public sealed partial class QueueRow(BookView view, string? coverPath, Func<QueueRow, int, Task> move) : ObservableObject
{
    public int ReadThroughId => view.Current.ReadThrough.Id;

    public string Title => view.Book.Title;

    public string? CoverPath => coverPath;

    public string Summary
    {
        get
        {
            var pages = PredictionText.Count(view.Book.TotalPages, "page");
            return view.Book.Authors.Length > 0 ? $"{pages} · {view.Book.Authors}" : pages;
        }
    }

    [ObservableProperty]
    public partial string Place { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string When { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }

    [RelayCommand]
    private Task MoveUpAsync() => move(this, -1);

    [RelayCommand]
    private Task MoveDownAsync() => move(this, 1);

    [RelayCommand]
    private Task OpenAsync() => Routes.ToBookAsync(view.Book.Id);
}
