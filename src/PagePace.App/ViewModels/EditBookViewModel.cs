using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PagePace.App.Services;
using PagePace.Core;
using PagePace.Core.Books;
using PagePace.Core.Data;
using PagePace.Core.Models;
using PagePace.Core.Tracking;

namespace PagePace.App.ViewModels;

public sealed partial class EditBookViewModel(
    TrackerService tracker,
    CoverStore covers,
    CoverDownloader downloader,
    AppPaths paths,
    IDialogs dialogs,
    ILogger<EditBookViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable, IQueryAttributable
{
    private const int PlaceholderPages = 300;

    /// <summary>Saving waits this long for a cover still downloading, then goes ahead without it.</summary>
    private static readonly TimeSpan LongestCoverWait = TimeSpan.FromSeconds(5);

    /// <summary>Covers saved while this form was open, so unused ones can be removed.</summary>
    private readonly List<string> _newCovers = [];

    private readonly CancellationTokenSource _closed = new();

    private int? _bookId;
    private Book? _original;
    private FoundBook? _found;
    private Task _coverDownload = Task.CompletedTask;
    private bool _isLoaded;
    private bool _isSaved;

    [ObservableProperty]
    public partial string PageTitle { get; set; } = "Add a book";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStart))]
    public partial bool IsNew { get; set; } = true;

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Authors { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Isbn { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalPages { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsPageCountEstimated { get; set; }

    [ObservableProperty]
    public partial string LastReadingPage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WordsPerPage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalWords { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPageMode), nameof(StartLabel))]
    public partial bool TracksPercent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStart))]
    public partial bool IsReadingNow { get; set; } = true;

    [ObservableProperty]
    public partial string StartPosition { get; set; } = string.Empty;

    [ObservableProperty]
    public partial DateTime StartedOn { get; set; } = DateTime.Today;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoverPath), nameof(HasCover))]
    public partial string? CoverFile { get; set; }

    [ObservableProperty]
    public partial bool IsFetchingCover { get; set; }

    public bool IsPageMode => !TracksPercent;

    public bool ShowStart => IsNew && IsReadingNow;

    public string StartLabel => TracksPercent ? "Percent already read" : "Page you're already on";

    public string? CoverPath => paths.CoverPath(CoverFile);

    public bool HasCover => CoverFile is not null;

    public bool CanTakePhoto { get; } = CoverStore.CanTakePhoto;

    public DateTime Today { get; } = DateTime.Today;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _bookId = Routes.ReadId(query, Routes.BookId);
        if (query.TryGetValue(Routes.Found, out var found))
            _found = found as FoundBook;
    }

    public Task LoadAsync() => RunAsync(async () =>
    {
        // Also appears after the photo picker closes, when reloading would discard what was typed.
        if (_isLoaded)
            return;
        _isLoaded = true;

        if (_bookId is not { } id)
        {
            FillFromCatalogue();
            return;
        }

        var view = (await tracker.GetLibraryAsync()).Find(id) ?? throw new TrackerException("That book no longer exists.");
        var book = _original = view.Book;
        PageTitle = "Edit book";
        IsNew = false;
        Title = book.Title;
        Authors = book.Authors;
        Isbn = book.Isbn ?? string.Empty;
        TotalPages = $"{book.TotalPages}";
        IsPageCountEstimated = book.IsPageCountEstimated;
        LastReadingPage = $"{book.LastReadingPage}";
        WordsPerPage = $"{book.WordsPerPage}";
        TotalWords = $"{book.TotalWords}";
        CoverFile = book.CoverFile;
        TracksPercent = view.Current.ReadThrough.TrackingMode == TrackingMode.Percent;
    });

    private void FillFromCatalogue()
    {
        if (_found is not { } found)
            return;

        Title = found.Title;
        Authors = found.Authors;
        Isbn = found.Isbn ?? string.Empty;
        TotalPages = $"{found.Pages}";
        IsPageCountEstimated = found.IsPageCountEstimated;

        // Runs on its own, so the form can be filled in meanwhile.
        if (found.CoverId is { } coverId)
            _coverDownload = DownloadCoverAsync(coverId);
    }

    private async Task DownloadCoverAsync(int coverId)
    {
        IsFetchingCover = true;
        try
        {
            if (await downloader.SaveAsync(coverId, _closed.Token) is not { } file)
                return;

            _newCovers.Add(file);

            // Too late if the reader has saved or left. Their own picture wins over this one.
            if (_isSaved || _closed.IsCancellationRequested)
                DiscardUnusedCovers();
            else
                CoverFile ??= file;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Could not save a downloaded cover");
        }
        finally
        {
            IsFetchingCover = false;
        }
    }

    [RelayCommand]
    private void UsePlaceholderPages()
    {
        TotalPages = $"{PlaceholderPages}";
        IsPageCountEstimated = true;
    }

    [RelayCommand]
    private Task PickCoverAsync() => SetCoverAsync(covers.PickAsync);

    [RelayCommand]
    private Task TakeCoverAsync() => SetCoverAsync(covers.TakeAsync);

    [RelayCommand]
    private void RemoveCover() => CoverFile = null;

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        await Task.WhenAny(_coverDownload, Task.Delay(LongestCoverWait));

        var book = new Book
        {
            Id = _original?.Id ?? 0,
            Title = Title ?? string.Empty,
            Authors = Authors ?? string.Empty,
            Isbn = Isbn,
            TotalPages = ReadNumber(TotalPages, "page count") ?? 0,
            IsPageCountEstimated = IsPageCountEstimated,
            LastReadingPage = ReadNumber(LastReadingPage, "last reading page"),
            WordsPerPage = ReadNumber(WordsPerPage, "words per page"),
            TotalWords = ReadNumber(TotalWords, "total words"),
            CoverFile = CoverFile,
            OpenLibraryKey = _original is null ? _found?.WorkKey : _original.OpenLibraryKey,
        };
        var mode = TracksPercent ? TrackingMode.Percent : TrackingMode.Page;

        if (_original is null)
        {
            var start = string.IsNullOrWhiteSpace(StartPosition) ? 0 : ProgressLogger.ParsePosition(StartPosition, mode);
            await tracker.AddBookAsync(book, IsReadingNow
                ? new NewReadThrough(ReadingStatus.Reading, mode, start, StartDay())
                : new NewReadThrough(ReadingStatus.WantToRead, mode));
        }
        else
        {
            await tracker.UpdateBookAsync(book, mode);
            if (_original.CoverFile != book.CoverFile)
                covers.Delete(_original.CoverFile);
        }

        _isSaved = true;
        DiscardUnusedCovers();
        await (_original is null ? Routes.BackToTabAsync() : Routes.BackAsync());
    });

    /// <summary>Called when the form closes for good, saved or not.</summary>
    public void Close()
    {
        _closed.Cancel();
        DiscardUnusedCovers();
    }

    private void DiscardUnusedCovers()
    {
        foreach (var cover in _newCovers.Where(c => !_isSaved || c != CoverFile))
            covers.Delete(cover);
        _newCovers.Clear();
    }

    /// <summary>Null means "today", which the tracker works out, as 1am still belongs to the day before.</summary>
    private DateOnly? StartDay() => StartedOn.Date == Today ? null : DateOnly.FromDateTime(StartedOn);

    private Task SetCoverAsync(Func<Task<string?>> choose) => RunAsync(async () =>
    {
        if (await choose() is not { } file)
            return;

        _newCovers.Add(file);
        CoverFile = file;
    });

    private static int? ReadNumber(string? text, string name)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        return int.TryParse(text, NumberStyles.AllowThousands | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.CurrentCulture, out var number)
            ? number
            : throw new TrackerException($"The {name} must be a whole number.");
    }
}
