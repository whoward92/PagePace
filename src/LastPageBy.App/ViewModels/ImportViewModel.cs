using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core;
using LastPageBy.Core.Import;
using LastPageBy.Core.Models;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class ImportViewModel(TrackerService tracker, IDialogs dialogs, ILogger<ImportViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable
{
    /// <summary>Thousands of books with long reviews fit well within this.</summary>
    private const int LargestFile = 20 * 1024 * 1024;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows), nameof(IsEmpty))]
    public partial IReadOnlyList<ImportRow> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string Summary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AddText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ChooseAllText { get; set; } = string.Empty;

    public bool HasRows => Rows.Count > 0;

    public bool IsEmpty => !HasRows;

    public Task LoadAsync() => Task.CompletedTask;

    [RelayCommand]
    private Task ChooseFileAsync() => RunAsync(async () =>
    {
        if (await FilePicker.Default.PickAsync(CsvFiles) is not { } file)
            return;

        var content = await ReadAsync(file);
        var owned = (await tracker.GetLibraryAsync()).Books.Select(b => b.Book).ToList();
        var (rows, summary) = await Task.Run(() => Preview(GoodreadsExport.Parse(content), owned));

        Rows = rows;
        Summary = summary;
        ShowChosen();
    });

    private static PickOptions CsvFiles { get; } = new()
    {
        PickerTitle = "Choose your Goodreads export",
        FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            // Apps disagree on what a .csv is, and a file with the wrong label could not be chosen at all.
            [DevicePlatform.Android] =
            [
                "text/csv", "text/comma-separated-values", "application/csv", "application/vnd.ms-excel", "text/plain",
                "application/octet-stream",
            ],
            [DevicePlatform.WinUI] = [".csv"],
        }),
    };

    private static async Task<byte[]> ReadAsync(FileResult file)
    {
        await using var source = await file.OpenReadAsync();
        using var content = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            content.Write(buffer, 0, read);
            if (content.Length > LargestFile)
                throw new TrackerException("That file is too large to be a Goodreads export.");
        }

        return content.ToArray();
    }

    private (IReadOnlyList<ImportRow> Rows, string Summary) Preview(GoodreadsFile file, IReadOnlyList<Book> ownedBooks)
    {
        if (file.Books.Count == 0)
            throw new TrackerException("There are no books in that file.");

        var owned = new BookMatcher(ownedBooks);
        var listed = new BookMatcher([], ignoresMissingSubtitles: false);
        var rows = new List<ImportRow>();
        foreach (var book in file.Books)
        {
            var problem = owned.Contains(book.Book) ? ImportProblem.Owned
                : listed.Contains(book.Book) ? ImportProblem.Repeated
                : ImportProblem.None;
            listed.Add(book.Book);
            rows.Add(new ImportRow(book, problem, ShowChosen));
        }

        // Books being read come first, because they have a question to answer.
        var ordered = rows.OrderBy(r => !r.IsPartWay).ToList();
        return (ordered, string.Join(" ", new[]
        {
            $"Found {PredictionText.Count(rows.Count, "book")}.",
            Describe(rows.Count(r => r.Problem == ImportProblem.Owned), "already in your library, so not ticked."),
            Describe(rows.Count(r => r.Problem == ImportProblem.Repeated), "listed twice, so ticked once."),
            Describe(rows.Count(r => r.IsGuessed), $"without a page count, set to {GoodreadsExport.PlaceholderPages} until you change it."),
            Describe(file.Unreadable, "left out for having no title."),
        }.Where(part => part is not null)));

        static string? Describe(int count, string what) => count > 0 ? $"{count:N0} {what}" : null;
    }

    private void ShowChosen()
    {
        var chosen = Rows.Count(r => r.IsChosen);
        AddText = $"Add {PredictionText.Count(chosen, "book")}";
        ChooseAllText = chosen == 0 ? "Tick all new" : "Untick all";
    }

    [RelayCommand]
    private void ChooseAll()
    {
        var isNoneChosen = !Rows.Any(r => r.IsChosen);
        foreach (var row in Rows)
            row.IsChosen = isNoneChosen && row.Problem == ImportProblem.None;
    }

    [RelayCommand]
    private Task AddAsync() => RunAsync(async () =>
    {
        var choices = Rows.Where(r => r.IsChosen).Select(r => r.ToChoice()).ToList();
        if (choices.Count == 0)
            throw new TrackerException("Tick at least one book to add.");

        await Task.Run(() => tracker.ImportAsync(choices));
        await Dialogs.AlertAsync("Added", $"{PredictionText.Count(choices.Count, "book")} from Goodreads. Find them in your library.");
        await Routes.BackToTabAsync();
    });
}

public enum ImportProblem
{
    None,
    Owned,
    Repeated,
}

public sealed partial class ImportRow(ImportedBook book, ImportProblem problem, Action chosenChanged) : ObservableObject
{
    public ImportProblem Problem => problem;

    public string Title => book.Book.Title;

    public string Authors => book.Book.Authors;

    /// <summary>Goodreads does not export how far along a book is, so the reader has to say.</summary>
    public bool IsPartWay => book.Status is ReadingStatus.Reading or ReadingStatus.Paused;

    public bool IsGuessed => book.Book.IsPageCountEstimated;

    public string Details => string.Join(" · ", new[]
    {
        book.FinishedOn is { } day ? $"Finished {day:d MMM yyyy}" : Display.Status(book.Status),
        Display.Stars(book.Rating),
        problem switch
        {
            ImportProblem.Owned => "In your library",
            ImportProblem.Repeated => "Listed twice",
            _ => string.Empty,
        },
    }.Where(part => part.Length > 0));

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = problem == ImportProblem.None;

    [ObservableProperty]
    public partial string CurrentPage { get; set; } = string.Empty;

    partial void OnIsChosenChanged(bool value) => chosenChanged();

    public ImportChoice ToChoice()
    {
        if (!IsPartWay || string.IsNullOrWhiteSpace(CurrentPage))
            return new ImportChoice(book);

        return int.TryParse(CurrentPage.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out var page)
            ? new ImportChoice(book, page)
            : throw new TrackerException($"Enter the page you're on in {Title} as a whole number, or leave it empty.");
    }
}
