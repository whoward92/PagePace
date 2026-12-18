using Microsoft.Extensions.Logging;
using LastPageBy.Core.Reminders;
using LastPageBy.Core.Tracking;
#if ANDROID
using Plugin.LocalNotification;
using Plugin.LocalNotification.Core.Models;
using Plugin.LocalNotification.Core.Models.AndroidOption;
#endif

namespace LastPageBy.App.Services;

/// <summary>Keeps the phone's pending reminders in step with the setting and with what has been read.</summary>
public sealed class Reminders
{
    private readonly TrackerService _tracker;
    private readonly ILogger<Reminders> _logger;

    public Reminders(TrackerService tracker, ILogger<Reminders> logger)
    {
        _tracker = tracker;
        _logger = logger;
        if (IsSupported)
            tracker.Changed += () => _ = RefreshAsync();
    }

#if ANDROID
    private const string Channel = "reading-reminder";

    /// <summary>One for each day ahead, so every reminder can be taken back.</summary>
    private static readonly int[] Ids = Enumerable.Range(7400, ReminderPlanner.DaysAhead).ToArray();

    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _latestRequest;

    public static bool IsSupported => true;

    public static void AddChannel(ILocalNotificationBuilder builder) =>
        builder.AddAndroid(android => android.AddChannel(new AndroidNotificationChannelRequest
        {
            Id = Channel,
            Name = "Daily reading reminder",
            Description = "A nudge on days you haven't read yet",
            Importance = AndroidImportance.Default,
        }));

    public Task<bool> AreAllowedAsync() => LocalNotificationCenter.Current.AreNotificationsEnabled();

    /// <summary>Asks for permission if it has not been given. Returns whether reminders can be shown.</summary>
    public async Task<bool> AskAsync() =>
        await AreAllowedAsync() || await LocalNotificationCenter.Current.RequestNotificationPermission();

    /// <summary>Plans the next two weeks again. Never throws: a missed reminder must not get in the way of reading.</summary>
    public async Task RefreshAsync()
    {
        var request = Interlocked.Increment(ref _latestRequest);
        await _gate.WaitAsync();
        try
        {
            // A later request is waiting, and will see everything this one would.
            if (request != _latestRequest)
                return;

            await Task.Run(ReplaceAllAsync);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not set reading reminders");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ReplaceAllAsync()
    {
        var center = LocalNotificationCenter.Current;
        var library = await _tracker.GetLibraryAsync();
        center.Cancel(Ids);

        if (library.Settings.ReminderAt is not { } at || !await AreAllowedAsync())
            return;

        foreach (var (id, reminder) in Ids.Zip(ReminderPlanner.Plan(library, at, _tracker.NowLocal)))
        {
            await center.Show(new NotificationRequest
            {
                NotificationId = id,
                Title = "Time to read",
                Description = reminder.Text,
                Schedule = new NotificationRequestSchedule
                {
                    NotifyTime = new DateTimeOffset(DateTime.SpecifyKind(reminder.Local, DateTimeKind.Local)),

                    // Exact alarms need a special permission that a reading nudge does not deserve.
                    // Without one, Android can be an hour late, and by default the library drops anything a minute late.
                    Android = new AndroidScheduleOptions
                    {
                        ScheduleMode = AndroidScheduleMode.InexactAllowWhileIdle,
                        AllowedDelay = TimeSpan.FromHours(2),
                    },
                },
                Android = new AndroidOptions
                {
                    ChannelId = Channel,
                    IconSmallName = new AndroidIcon("ic_reminder"),
                },
            });
        }
    }
#else
    public static bool IsSupported => false;

    public Task<bool> AreAllowedAsync() => Task.FromResult(false);

    public Task<bool> AskAsync() => Task.FromResult(false);

    public Task RefreshAsync() => Task.CompletedTask;
#endif
}
