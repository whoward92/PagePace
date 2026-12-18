using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Progress;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class BookViewModel(
    TrackerService tracker,
    ProgressLogger progress,
    CoverStore covers,
    AppPaths paths,
    IDialogs dialogs,
    ILogger<BookViewModel> logger) : BaseViewModel(dialogs, logger), ILoadable, ITicking, IQueryAttributable
{
    private int _bookId;
    private BookView? _view;
    private ActiveTimer? _timer;

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Authors { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? CoverPath { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Position { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double Fraction { get; set; }

    [ObservableProperty]
    public partial string Headline { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Detail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FinishBy { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasFinishBy { get; set; }

    /// <summary>A finish-by date can be set, changed or removed.</summary>
    [ObservableProperty]
    public partial bool CanPlanFinish { get; set; }

    [ObservableProperty]
    public partial string PlanFinishText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsPickingFinishBy { get; set; }

    [ObservableProperty]
    public partial DateTime FinishByDate { get; set; } = DateTime.Today;

    [ObservableProperty]
    public partial DateTime Today { get; set; } = DateTime.Today;

    [ObservableProperty]
    public partial string WordsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Review { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EarlierReads { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Placeholder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewPosition { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsReading { get; set; }

    [ObservableProperty]
    public partial bool IsTimed { get; set; }

    [ObservableProperty]
    public partial bool CanStartTimer { get; set; }

    /// <summary>While timed, progress is logged by stopping the timer.</summary>
    [ObservableProperty]
    public partial bool CanLog { get; set; }

    [ObservableProperty]
    public partial string TimerText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsStarted { get; set; }

    [ObservableProperty]
    public partial bool CanStart { get; set; }

    [ObservableProperty]
    public partial bool CanResume { get; set; }

    [ObservableProperty]
    public partial bool CanReadAgain { get; set; }

    [ObservableProperty]
    public partial bool CanFinish { get; set; }

    [ObservableProperty]
    public partial string ResumeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<SessionRow> Sessions { get; set; } = [];

    [ObservableProperty]
    public partial string TagsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<NoteRow> Notes { get; set; } = [];

    [ObservableProperty]
    public partial string SeriesTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSeries { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<SeriesRow> SeriesBooks { get; set; } = [];

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (Routes.ReadId(query, Routes.BookId) is { } id)
            _bookId = id;
    }

    public Task LoadAsync() => RunAsync(ReloadAsync);

    private async Task ReloadAsync()
    {
        var library = await tracker.GetLibraryAsync();
        _view = library.Find(_bookId);
        if (_view is not { } view)
        {
            await Routes.BackAsync();
            return;
        }

        var (readThrough, timeline, prediction, _) = view.Current;
        var mode = readThrough.TrackingMode;

        Title = view.Book.Title;
        Authors = view.Book.Authors;
        CoverPath = paths.CoverPath(view.Book.CoverFile);
        Position = Display.Position(view);
        Fraction = timeline.Fraction;
        Placeholder = mode == TrackingMode.Percent ? "Now at %" : "Now on page";

        IsReading = view.Status == ReadingStatus.Reading;
        IsStarted = view.Status != ReadingStatus.WantToRead;
        CanStart = view.Status == ReadingStatus.WantToRead;
        CanResume = view.Status is ReadingStatus.Paused or ReadingStatus.Finished or ReadingStatus.Abandoned;
        CanReadAgain = view.Status is ReadingStatus.Finished or ReadingStatus.Abandoned;
        _timer = view == library.TimedBook ? library.Timer : null;
        IsTimed = _timer is not null;
        CanLog = IsReading && !IsTimed;
        CanStartTimer = IsReading && library.Timer is null;
        CanFinish = !IsTimed && view.Status is ReadingStatus.Reading or ReadingStatus.Paused;
        Tick();
        ResumeText = view.Status == ReadingStatus.Paused ? "Resume" : "Reopen";

        StatusText = view.Status switch
        {
            ReadingStatus.Finished when readThrough.FinishedOn is { } day => $"Finished {day:d MMM yyyy}",
            ReadingStatus.Reading when readThrough.StartedOn is { } day => $"Reading since {day:d MMM yyyy}",
            _ => Display.Status(view.Status),
        };
        Headline = prediction is null ? string.Empty : PredictionText.Headline(prediction, library.Today);
        Detail = prediction is null ? string.Empty : PredictionText.Detail(prediction, library.Today);
        ShowFinishBy(view.Current, library.Today);
        WordsText = !IsStarted
            ? PredictionText.Count(view.Book.TotalPages, "page")
            : readThrough.IsImported && timeline.Entries.Count == 0
                ? $"{PredictionText.Count(timeline.StartPages, "page")} · from Goodreads"
                : $"{PredictionText.Count(timeline.PagesRead, "page")} logged · {Display.Words(view.Current.WordsRead)}";
        Review = string.Join(Environment.NewLine,
            new[] { Display.Stars(readThrough.Rating), readThrough.Review }.Where(s => !string.IsNullOrEmpty(s)));
        EarlierReads = string.Join(Environment.NewLine, view.ReadThroughs.Skip(1).Select(EarlierRead));
        TagsText = string.Join(" · ", view.Tags);
        Notes = view.Notes.Select(n => new NoteRow(n, EditNoteAsync, DeleteNoteAsync)).ToList();
        SeriesTitle = view.Book.SeriesName ?? string.Empty;
        SeriesBooks = library.Series(view.Book.SeriesName).Select(b => new SeriesRow(b, b == view)).ToList();
        HasSeries = SeriesBooks.Count > 0;
        Sessions = timeline.Entries.Reverse().Select(e => new SessionRow(e, mode, EditSessionAsync, DeleteSessionAsync)).ToList();
    }

    private void ShowFinishBy(ReadThroughView read, DateOnly today)
    {
        Today = today.ToDateTime(TimeOnly.MinValue);
        FinishBy = read.FinishBy is { } plan ? PredictionText.FinishBy(plan, today) : string.Empty;
        HasFinishBy = read.FinishBy is not null;
        IsPickingFinishBy = false;
        CanPlanFinish = IsReading && read.Timeline.RemainingPages > 0;
        PlanFinishText = HasFinishBy ? "Change finish-by date" : "Set a finish-by date";

        // Start from the date already set, else the predicted one, else a fortnight away.
        var suggested = read.FinishBy?.Date ?? (read.Prediction?.Kind == PredictionKind.Estimate ? read.Prediction.Likely : null);
        FinishByDate = suggested is { } day && day >= today ? day.ToDateTime(TimeOnly.MinValue) : Today.AddDays(14);
    }

    [RelayCommand]
    private void PickFinishBy()
    {
        IsPickingFinishBy = true;
        CanPlanFinish = false;
    }

    [RelayCommand]
    private Task SaveFinishByAsync() =>
        ChangeAsync(id => tracker.SetFinishByAsync(id, DateOnly.FromDateTime(FinishByDate)));

    [RelayCommand]
    private Task RemoveFinishByAsync() => ChangeAsync(id => tracker.SetFinishByAsync(id, null));

    [RelayCommand]
    private void CancelFinishBy()
    {
        IsPickingFinishBy = false;
        CanPlanFinish = true;
    }

    public void Tick()
    {
        if (_timer is { } timer)
            TimerText = Display.Timer(timer, tracker.NowUtc);
    }

    private static string EarlierRead(ReadThroughView read)
    {
        var dates = (read.ReadThrough.StartedOn, read.ReadThrough.FinishedOn) switch
        {
            ({ } from, { } to) => $"{from:d MMM yyyy} to {to:d MMM yyyy}",
            ({ } from, null) => $"Started {from:d MMM yyyy}, abandoned",
            _ => Display.Status(read.ReadThrough.Status),
        };
        var summary = $"{dates} {Display.Stars(read.ReadThrough.Rating)}".TrimEnd();
        return string.IsNullOrEmpty(read.ReadThrough.Review)
            ? summary
            : summary + Environment.NewLine + read.ReadThrough.Review;
    }

    [RelayCommand]
    private Task UpdateAsync() => RunAsync(async () =>
    {
        if (_view is { } view && await progress.LogAsync(view, NewPosition))
        {
            NewPosition = string.Empty;
            await ReloadAsync();
        }
    });

    [RelayCommand]
    private Task StartTimerAsync() => RunAsync(async () =>
    {
        if (_view is not { } view)
            return;

        if (await progress.StartTimerAsync(view))
            await Routes.ToTimerAsync();
    });

    [RelayCommand]
    private static Task OpenTimerAsync() => Routes.ToTimerAsync();

    [RelayCommand]
    private Task StartAsync() => ChangeAsync(tracker.StartAsync);

    [RelayCommand]
    private Task PauseAsync() => ChangeAsync(tracker.PauseAsync);

    [RelayCommand]
    private Task ResumeAsync() => ChangeAsync(tracker.ResumeAsync);

    [RelayCommand]
    private Task ReadAgainAsync() => ChangeAsync(_ => tracker.ReadAgainAsync(_bookId));

    [RelayCommand]
    private Task AbandonAsync() => RunAsync(async () =>
    {
        if (_view is { } view && await Dialogs.ConfirmAsync(
                "Abandon this book?", "Your pages stay in your history, and you can reopen it later.", "Abandon"))
        {
            await tracker.AbandonAsync(view.Current.ReadThrough.Id);
            await ReloadAsync();
        }
    });

    [RelayCommand]
    private Task FinishAsync() => Routes.ToFinishAsync(_bookId);

    [RelayCommand]
    private Task EditAsync() => Routes.ToEditBookAsync(_bookId);

    [RelayCommand]
    private Task AddSessionAsync() => Routes.ToNewSessionAsync(_bookId);

    [RelayCommand]
    private Task DeleteAsync() => RunAsync(async () =>
    {
        if (_view is not { } view || !await Dialogs.ConfirmAsync(
                "Delete this book?",
                $"This permanently removes {view.Book.Title} and all its reading history, including from your totals.",
                "Delete"))
        {
            return;
        }

        await tracker.DeleteBookAsync(_bookId);
        covers.Delete(view.Book.CoverFile);
        await Routes.BackAsync();
    });

    [RelayCommand]
    private Task AddNoteAsync() => Routes.ToNewNoteAsync(_bookId);

    private Task EditNoteAsync(int noteId) => Routes.ToEditNoteAsync(_bookId, noteId);

    private Task DeleteNoteAsync(int noteId) => RunAsync(async () =>
    {
        if (await Dialogs.ConfirmAsync("Delete this note?", "It can't be brought back.", "Delete"))
        {
            await tracker.DeleteNoteAsync(noteId);
            await ReloadAsync();
        }
    });

    private Task EditSessionAsync(int sessionId) => Routes.ToEditSessionAsync(_bookId, sessionId);

    private Task DeleteSessionAsync(int sessionId) => RunAsync(async () =>
    {
        if (await Dialogs.ConfirmAsync(
                "Delete this entry?", "If you logged a later page, that entry takes over these pages.", "Delete"))
        {
            await tracker.DeleteSessionAsync(sessionId);
            await ReloadAsync();
        }
    });

    private Task ChangeAsync(Func<int, Task> change) => RunAsync(async () =>
    {
        if (_view is { } view)
        {
            await change(view.Current.ReadThrough.Id);
            await ReloadAsync();
        }
    });
}

public sealed partial class NoteRow(Note note, Func<int, Task> edit, Func<int, Task> delete)
{
    public string Text => note.Kind == NoteKind.Quote ? $"“{note.Text}”" : note.Text;

    public FontAttributes Style => note.Kind == NoteKind.Quote ? FontAttributes.Italic : FontAttributes.None;

    public string Where => note.Position is { } position
        ? PredictionText.Capitalise(Timeline.Describe(position, note.PositionUnit))
        : $"{DateTime.SpecifyKind(note.CreatedUtc, DateTimeKind.Utc).ToLocalTime():d MMM yyyy}";

    [RelayCommand]
    private Task EditAsync() => edit(note.Id);

    [RelayCommand]
    private Task DeleteAsync() => delete(note.Id);
}

public sealed partial class SeriesRow(BookView view, bool isThisOne)
{
    public string Title => view.Book.SeriesNumber is { } number ? $"{number:0.##}. {view.Book.Title}" : view.Book.Title;

    public string Summary => isThisOne ? "This book" : Display.Status(view.Status);

    public bool CanOpen => !isThisOne;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private Task OpenAsync() => Routes.ToBookAsync(view.Book.Id);
}

public sealed partial class SessionRow(
    TimelineEntry entry, TrackingMode mode, Func<int, Task> edit, Func<int, Task> delete)
{
    public string When => $"{entry.Session.LoggedLocal:ddd d MMM yyyy, HH:mm}";

    public string What
    {
        get
        {
            var to = Timeline.Describe(entry.ToPosition, mode);
            if (entry.Session.Kind == SessionKind.MovedBack)
                return $"Went back to {to}";

            var time = entry.Session.DurationSeconds is { } seconds
                ? $" in {PredictionText.Duration(seconds / 3600.0)}"
                : string.Empty;
            return $"{PredictionText.Count(entry.Pages, "page")}{time}, to {to}";
        }
    }

    public bool CanEdit => entry.Session.Kind == SessionKind.Reading;

    [RelayCommand]
    private Task EditAsync() => edit(entry.Session.Id);

    [RelayCommand]
    private Task DeleteAsync() => delete(entry.Session.Id);
}
