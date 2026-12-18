using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core;
using LastPageBy.Core.Models;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class NoteViewModel(TrackerService tracker, IDialogs dialogs, ILogger<NoteViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable, IQueryAttributable
{
    private int _bookId;
    private int? _noteId;
    private TrackingMode _unit;
    private bool _isLoaded;

    [ObservableProperty]
    public partial string PageTitle { get; set; } = "Add a note";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextLabel))]
    public partial bool IsQuote { get; set; }

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PositionLabel { get; set; } = "Page";

    [ObservableProperty]
    public partial string Position { get; set; } = string.Empty;

    public string TextLabel => IsQuote ? "The quote" : "Your note";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _bookId = Routes.ReadId(query, Routes.BookId) ?? 0;
        _noteId = Routes.ReadId(query, Routes.NoteId);
    }

    public Task LoadAsync() => RunAsync(async () =>
    {
        if (_isLoaded)
            return;
        _isLoaded = true;

        var view = (await tracker.GetLibraryAsync()).Find(_bookId) ?? throw new TrackerException("That book no longer exists.");
        _unit = view.Current.ReadThrough.TrackingMode;

        if (_noteId is { } id)
        {
            var note = view.Notes.FirstOrDefault(n => n.Id == id) ?? throw new TrackerException("That note no longer exists.");
            PageTitle = "Edit note";
            IsQuote = note.Kind == NoteKind.Quote;
            Text = note.Text;
            Show(note.Position);
            if (note.Position is not null)
                _unit = note.PositionUnit;
        }
        else if (view.Status == ReadingStatus.Reading && view.Current.Timeline.CurrentPosition > 0)
        {
            Show(view.Current.Timeline.CurrentPosition);
        }

        PositionLabel = _unit == TrackingMode.Percent ? "Percent, if you like" : "Page, if you like";
    });

    private void Show(double? position) => Position = position?.ToString("0.##", CultureInfo.CurrentCulture) ?? string.Empty;

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        await tracker.SaveNoteAsync(new Note
        {
            Id = _noteId ?? 0,
            BookId = _bookId,
            Kind = IsQuote ? NoteKind.Quote : NoteKind.Note,
            Text = Text,
            Position = string.IsNullOrWhiteSpace(Position) ? null : ProgressLogger.ParsePosition(Position, _unit),
            PositionUnit = _unit,
        });
        await Routes.BackAsync();
    });
}
