using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core;
using LastPageBy.Core.Models;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

public sealed partial class SessionViewModel(TrackerService tracker, IDialogs dialogs, ILogger<SessionViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable, IQueryAttributable
{
    private int _bookId;
    private int? _sessionId;
    private int _readThroughId;
    private TrackingMode _mode;
    private DateTime? _originalTime;
    private bool _isLoaded;

    [ObservableProperty]
    public partial string PageTitle { get; set; } = "Add past reading";

    [ObservableProperty]
    public partial DateTime Date { get; set; } = DateTime.Today;

    [ObservableProperty]
    public partial TimeSpan Time { get; set; }

    [ObservableProperty]
    public partial string PositionLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Position { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Minutes { get; set; } = string.Empty;

    public DateTime Today { get; } = DateTime.Today;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _bookId = Routes.ReadId(query, Routes.BookId) ?? 0;
        _sessionId = Routes.ReadId(query, Routes.SessionId);
    }

    public Task LoadAsync() => RunAsync(async () =>
    {
        if (_isLoaded)
            return;
        _isLoaded = true;

        var view = (await tracker.GetLibraryAsync()).Find(_bookId) ?? throw new TrackerException("That book no longer exists.");
        _readThroughId = view.Current.ReadThrough.Id;
        _mode = view.Current.ReadThrough.TrackingMode;
        PositionLabel = _mode == TrackingMode.Percent ? "Percent you got to" : "Page you got to";

        var when = tracker.NowLocal;
        if (_sessionId is { } id)
        {
            var session = view.Current.Timeline.Entries.FirstOrDefault(e => e.Session.Id == id)?.Session
                ?? throw new TrackerException("That entry no longer exists.");
            PageTitle = "Edit entry";
            when = session.LoggedLocal;
            _originalTime = when;
            Position = session.EndPosition.ToString("0.##", CultureInfo.CurrentCulture);
            Minutes = session.DurationSeconds is { } seconds ? $"{Math.Max(1, seconds / 60)}" : string.Empty;
        }

        Date = when.Date;
        Time = new TimeSpan(when.Hour, when.Minute, 0);
    });

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        int? seconds = null;
        if (!string.IsNullOrWhiteSpace(Minutes))
        {
            seconds = int.TryParse(Minutes, NumberStyles.None, CultureInfo.CurrentCulture, out var minutes) && minutes <= 24 * 60
                ? minutes * 60
                : throw new TrackerException("Enter reading time in whole minutes, up to 24 hours.");
        }

        // The pickers drop seconds. Keep the exact time when it was not touched, so entries stay in order.
        var when = Date.Date + Time;
        if (_originalTime is { } original && when == original.Date + new TimeSpan(original.Hour, original.Minute, 0))
            when = original;

        await tracker.SaveSessionAsync(_readThroughId, _sessionId, when, ProgressLogger.ParsePosition(Position, _mode), seconds);
        await Routes.BackAsync();
    });
}
