using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class FinishViewModel(TrackerService tracker, IDialogs dialogs, ILogger<FinishViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable, IQueryAttributable
{
    private int _bookId;
    private int _readThroughId;
    private bool _isLoaded;

    [ObservableProperty]
    public partial string BookTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RemainingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial DateTime FinishedOn { get; set; } = DateTime.Today;

    [ObservableProperty]
    public partial DateTime Today { get; set; } = DateTime.Today;

    [ObservableProperty]
    public partial string Review { get; set; } = string.Empty;

    public IReadOnlyList<string> Ratings { get; } =
        ["No rating", .. Enumerable.Range(1, 5).Select(stars => Display.Stars(stars))];

    [ObservableProperty]
    public partial int RatingIndex { get; set; }

    public void ApplyQueryAttributes(IDictionary<string, object> query) =>
        _bookId = Routes.ReadId(query, Routes.BookId) ?? 0;

    public Task LoadAsync() => RunAsync(async () =>
    {
        if (_isLoaded)
            return;
        _isLoaded = true;

        var library = await tracker.GetLibraryAsync();
        var view = library.Find(_bookId) ?? throw new TrackerException("That book no longer exists.");
        var remaining = view.Current.Timeline.RemainingPages;
        _readThroughId = view.Current.ReadThrough.Id;
        BookTitle = view.Book.Title;
        RemainingText = view.Current.IsPlaceUnknown
            ? "Its pages will count in your all-time total, but not as reading done on this day."
            : remaining > 0
            ? $"The last {PredictionText.Count(remaining, "page")} will be logged on this day."
            : string.Empty;
        Today = library.Today.ToDateTime(TimeOnly.MinValue);
        FinishedOn = Today;
        RatingIndex = view.Current.ReadThrough.Rating ?? 0;
        Review = view.Current.ReadThrough.Review ?? string.Empty;
    });

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        await tracker.FinishAsync(
            _readThroughId, DateOnly.FromDateTime(FinishedOn), RatingIndex > 0 ? RatingIndex : null, Review);
        await Routes.BackAsync();
    });
}
