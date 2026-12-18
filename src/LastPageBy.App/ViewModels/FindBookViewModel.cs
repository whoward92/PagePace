using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core.Books;
using LastPageBy.Core.Models;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class FindBookViewModel(
    OpenLibraryClient catalogue,
    CoverDownloader covers,
    TrackerService tracker,
    IDialogs dialogs,
    ILogger<FindBookViewModel> logger) : BaseViewModel(dialogs, logger), ILoadable, IQueryAttributable
{
    private const int CoversAtOnce = 4;

    private CancellationTokenSource _leaving = new();

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<FoundRow> Results { get; set; } = [];

    /// <summary>Says why the list is empty.</summary>
    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    public bool CanScan { get; } = BarcodeScanner.IsSupported;

    public Task LoadAsync()
    {
        Return();
        return Task.CompletedTask;
    }

    /// <summary>Stops any search still running, so its outcome cannot pop up over another page.</summary>
    public void Leave() => _leaving.Cancel();

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (!query.TryGetValue(Routes.Isbn, out var value) || value is not string isbn)
            return;

        // Back from the scanner. This can come before the page has reappeared.
        Return();
        SearchText = isbn;
        SearchCommand.Execute(null);
    }

    private void Return()
    {
        if (_leaving.IsCancellationRequested)
            _leaving = new CancellationTokenSource();
    }

    [RelayCommand]
    private Task SearchAsync() => RunAsync(async () =>
    {
        var cancel = _leaving.Token;
        var text = SearchText ?? string.Empty;
        Results = [];
        Message = string.Empty;
        try
        {
            var found = await catalogue.SearchAsync(text, cancel);
            var owned = (await tracker.GetLibraryAsync()).Books;
            Results = found.Select(book => new FoundRow(book, owned.Any(b => IsSame(b.Book, book)))).ToList();
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (Results.Count == 0)
            Message = $"Nothing found for “{text.Trim()}”. Try fewer words, or enter it yourself.";

        // Not awaited: the list is usable straight away and pictures appear as they arrive.
        _ = LoadCoversAsync(Results, cancel);
    });

    [RelayCommand]
    private Task ScanAsync() => RunAsync(BarcodeScanner.OpenAsync);

    /// <summary>Carries over what was typed, so nothing has to be entered twice.</summary>
    [RelayCommand]
    private Task EnterMyselfAsync()
    {
        var typed = SearchText?.Trim() ?? string.Empty;
        return Routes.ToNewBookAsync(new FoundBook
        {
            Title = Isbn.LooksLikeIsbn(typed) ? string.Empty : typed,
            Isbn = Isbn.ToIsbn13(typed),
        });
    }

    private static bool IsSame(Book owned, FoundBook found) =>
        (found.WorkKey is not null && owned.OpenLibraryKey == found.WorkKey) ||
        (found.Isbn is not null && Isbn.ToIsbn13(owned.Isbn) == found.Isbn);

    private async Task LoadCoversAsync(IReadOnlyList<FoundRow> rows, CancellationToken cancel)
    {
        try
        {
            await Parallel.ForEachAsync(
                rows.Where(r => r.Book.CoverId is not null),
                new ParallelOptions { MaxDegreeOfParallelism = CoversAtOnce, CancellationToken = cancel },
                async (row, token) => row.Cover = await covers.ThumbnailAsync(row.Book.CoverId!.Value, token));
        }
        catch (OperationCanceledException)
        {
            // Left the page. Rows without a picture show the title's first letter.
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Could not load search covers");
        }
    }
}

public sealed partial class FoundRow(FoundBook book, bool isOwned) : ObservableObject
{
    public FoundBook Book => book;

    public string Title => book.Title;

    public string Authors => book.Authors;

    public bool IsOwned => isOwned;

    public string Summary => string.Join(" · ", new[]
    {
        book.FirstPublished is { } year ? $"{year}" : null,
        book.Pages is { } pages ? (book.IsPageCountEstimated ? "about " : "") + PredictionText.Count(pages, "page") : null,
    }.Where(part => part is not null));

    [ObservableProperty]
    public partial ImageSource? Cover { get; set; }

    [RelayCommand]
    private Task ChooseAsync() => Routes.ToNewBookAsync(book);
}
