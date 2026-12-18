using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.Core;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;

namespace LastPageBy.App.ViewModels;

public sealed partial class SettingsViewModel(
    LastPageByDatabase database, BackupFiles backups, Reminders reminders, IDialogs dialogs, ILogger<SettingsViewModel> logger)
    : BaseViewModel(dialogs, logger), ILoadable
{
    private static readonly TimeSpan UsualReminderTime = TimeSpan.FromHours(20);

    private bool _isLoaded;

    [ObservableProperty]
    public partial string DailyPageGoal { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string YearlyBookGoal { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WordsPerPage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int DayEndHour { get; set; }

    public bool CanRemind { get; } = Reminders.IsSupported;

    [ObservableProperty]
    public partial bool IsReminderOn { get; set; }

    [ObservableProperty]
    public partial TimeSpan ReminderTime { get; set; } = UsualReminderTime;

    /// <summary>The reminder is on, but Android is not letting it through.</summary>
    [ObservableProperty]
    public partial bool IsReminderBlocked { get; set; }

    public IReadOnlyList<string> DayEndHours { get; } =
        ["Midnight", .. Enumerable.Range(1, 11).Select(hour => $"{hour}am")];

    public string Version { get; } = $"Last Page By {AppInfo.Current.VersionString}";

    public Task LoadAsync() => RunAsync(async () =>
    {
        if (_isLoaded)
            return;
        _isLoaded = true;
        await ReloadAsync();
    });

    private async Task ReloadAsync()
    {
        var settings = await database.GetSettingsAsync();
        WordsPerPage = $"{settings.WordsPerPage}";
        DayEndHour = settings.DayEndHour;
        DailyPageGoal = ShowGoal(settings.DailyPageGoal);
        YearlyBookGoal = ShowGoal(settings.YearlyBookGoal);
        IsReminderOn = settings.ReminderAt is not null;
        ReminderTime = settings.ReminderAt?.ToTimeSpan() ?? UsualReminderTime;
        IsReminderBlocked = CanRemind && IsReminderOn && !await reminders.AreAllowedAsync();
    }

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (!int.TryParse(WordsPerPage, NumberStyles.None, CultureInfo.CurrentCulture, out var words))
            throw new TrackerException("Enter words per page as a whole number.");

        if (CanRemind && IsReminderOn && !await reminders.AskAsync())
        {
            throw new TrackerException(
                "Reminders need permission to send notifications. Allow them for Last Page By in your phone's settings, or turn the reminder off.");
        }

        await database.SaveSettingsAsync(new AppSettings
        {
            WordsPerPage = words,
            DayEndHour = DayEndHour,
            DailyPageGoal = ReadGoal(DailyPageGoal, "daily pages"),
            YearlyBookGoal = ReadGoal(YearlyBookGoal, "books a year"),
            ReminderAt = IsReminderOn ? TimeOnly.FromTimeSpan(ReminderTime) : null,
        });
        await reminders.RefreshAsync();
        await Routes.BackAsync();
    });

    private static string ShowGoal(int goal) => goal > 0 ? $"{goal}" : string.Empty;

    /// <summary>An empty box means no goal.</summary>
    private static int ReadGoal(string text, string name) =>
        string.IsNullOrWhiteSpace(text) ? 0
        : int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out var goal) ? goal
        : throw new TrackerException($"Enter your goal for {name} as a whole number, or leave it empty.");

    [RelayCommand]
    private static Task ImportAsync() => Routes.ToImportAsync();

    [RelayCommand]
    private Task BackUpAsync() => RunAsync(async () =>
    {
        if (await backups.ExportAsync() is { } path)
            await Dialogs.AlertAsync("Backup saved", path);
    });

    [RelayCommand]
    private Task RestoreAsync() => RunAsync(async () =>
    {
        if (await BackupFiles.PickAsync() is not { } file)
            return;

        if (!await Dialogs.ConfirmAsync(
                "Replace everything?",
                $"All books, history, covers and settings on this device will be replaced by {file.FileName}.",
                "Replace"))
        {
            return;
        }

        await backups.RestoreAsync(file);

        // The backup may come from another phone, where reminders were allowed.
        if (CanRemind && (await database.GetSettingsAsync()).ReminderAt is not null)
            await reminders.AskAsync();
        await reminders.RefreshAsync();
        await ReloadAsync();
        await Dialogs.AlertAsync("Restored", "Your books and history are back.");
    });
}
