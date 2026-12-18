using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class LibraryViewModel(
    TrackerService tracker, AppPaths paths, IDialogs dialogs, ILogger<LibraryViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable
{
    private const string AllBooks = "All books";
    private const string AllTags = "All tags";

    private static readonly ReadingStatus[] StatusOrder =
    [
        ReadingStatus.Reading, ReadingStatus.Paused, ReadingStatus.WantToRead, ReadingStatus.Finished, ReadingStatus.Abandoned,
    ];

    private IReadOnlyList<BookView> _books = [];

    public IReadOnlyList<string> Filters { get; } = [AllBooks, .. StatusOrder.Select(Display.Status)];

    [ObservableProperty]
    public partial string SelectedFilter { get; set; } = AllBooks;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTags))]
    public partial IReadOnlyList<string> TagFilters { get; set; } = [AllTags];

    [ObservableProperty]
    public partial string SelectedTag { get; set; } = AllTags;

    public bool HasTags => TagFilters.Count > 1;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<LibraryRow> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string EmptyText { get; set; } = string.Empty;

    public Task LoadAsync() => RunAsync(async () =>
    {
        var library = await tracker.GetLibraryAsync();
        _books = library.Books;

        // A new list makes the picker forget its choice, so only replace it when it differs.
        string[] tags = [AllTags, .. library.Tags];
        if (!tags.SequenceEqual(TagFilters))
        {
            var selected = SelectedTag;
            TagFilters = tags;
            SelectedTag = tags.Contains(selected) ? selected : AllTags;
        }

        ApplyFilter();
    });

    partial void OnSelectedTagChanged(string value) => ApplyFilter();

    partial void OnSelectedFilterChanged(string value) => ApplyFilter();

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    [RelayCommand]
    private static Task AddBookAsync() => Routes.ToFindBookAsync();

    private void ApplyFilter()
    {
        var search = SearchText?.Trim() ?? string.Empty;
        Rows = _books
            .Where(b => SelectedFilter is null or AllBooks || Display.Status(b.Status) == SelectedFilter)
            .Where(b => search.Length == 0 || Contains(b.Book.Title, search) || Contains(b.Book.Authors, search) || b.Book.Isbn == search ||
                Contains(b.Book.SeriesName ?? string.Empty, search) || b.Tags.Any(t => Contains(t, search)))
            .Where(b => SelectedTag is null or AllTags || b.Tags.Contains(SelectedTag))
            .OrderBy(b => Array.IndexOf(StatusOrder, b.Status))
            .ThenByDescending(b => b.LastActive)
            .Select(b => new LibraryRow(b, paths.CoverPath(b.Book.CoverFile)))
            .ToList();
        EmptyText = _books.Count == 0 ? "No books yet. Add your first one." : "No books match.";
    }

    // Ignores accents as well as case, so "Bronte" finds "Brontë".
    private static bool Contains(string text, string search) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(
            text, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}

public sealed partial class LibraryRow(BookView view, string? coverPath)
{
    public string Title => view.Book.Title;

    public string Authors => view.Book.Authors;

    public string Series => Display.Series(view.Book);

    public bool IsInSeries => Series.Length > 0;

    public string? CoverPath => coverPath;

    public string Summary => view.Status switch
    {
        ReadingStatus.Reading or ReadingStatus.Paused => $"{Display.Status(view.Status)} · {view.Current.Timeline.Fraction:P0}",
        ReadingStatus.Finished when view.Current.ReadThrough.Rating is { } rating => $"Finished · {Display.Stars(rating)}",
        _ => Display.Status(view.Status),
    };

    [RelayCommand]
    private Task OpenAsync() => Routes.ToBookAsync(view.Book.Id);
}
