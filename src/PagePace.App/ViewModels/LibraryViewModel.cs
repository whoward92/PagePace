using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PagePace.App.Services;
using PagePace.Core.Data;
using PagePace.Core.Models;
using PagePace.Core.Tracking;

namespace PagePace.App.ViewModels;

public sealed partial class LibraryViewModel(
    TrackerService tracker, AppPaths paths, IDialogs dialogs, ILogger<LibraryViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable
{
    private const string AllBooks = "All books";

    private static readonly ReadingStatus[] StatusOrder =
    [
        ReadingStatus.Reading, ReadingStatus.Paused, ReadingStatus.WantToRead, ReadingStatus.Finished, ReadingStatus.Abandoned,
    ];

    private IReadOnlyList<BookView> _books = [];

    public IReadOnlyList<string> Filters { get; } = [AllBooks, .. StatusOrder.Select(Display.Status)];

    [ObservableProperty]
    public partial string SelectedFilter { get; set; } = AllBooks;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<LibraryRow> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string EmptyText { get; set; } = string.Empty;

    public Task LoadAsync() => RunAsync(async () =>
    {
        _books = (await tracker.GetLibraryAsync()).Books;
        ApplyFilter();
    });

    partial void OnSelectedFilterChanged(string value) => ApplyFilter();

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    [RelayCommand]
    private static Task AddBookAsync() => Routes.ToFindBookAsync();

    private void ApplyFilter()
    {
        var search = SearchText?.Trim() ?? string.Empty;
        Rows = _books
            .Where(b => SelectedFilter is null or AllBooks || Display.Status(b.Status) == SelectedFilter)
            .Where(b => search.Length == 0 || Contains(b.Book.Title, search) || Contains(b.Book.Authors, search) || b.Book.Isbn == search)
            .OrderBy(b => Array.IndexOf(StatusOrder, b.Status))
            .ThenByDescending(Display.LastActive)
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
