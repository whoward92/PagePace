using LiveChartsCore.SkiaSharpView.Maui;
using Microsoft.Extensions.Logging;
using LastPageBy.App.Services;
using LastPageBy.App.ViewModels;
using LastPageBy.App.Views;
using LastPageBy.Core.Backup;
using LastPageBy.Core.Books;
using LastPageBy.Core.Data;
using LastPageBy.Core.Tracking;
using SkiaSharp.Views.Maui.Controls.Hosting;
#if ANDROID
using Plugin.LocalNotification;
using ZXing.Net.Maui.Controls;
#endif

namespace LastPageBy.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp()
            .UseLiveCharts()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

#if ANDROID
        builder.UseBarcodeReader();
        builder.UseLocalNotification(Reminders.AddChannel);
#endif

#if DEBUG
        builder.Logging.AddDebug();
#endif

        var services = builder.Services;

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new AppPaths(
            FileSystem.AppDataDirectory, Path.Combine(FileSystem.CacheDirectory, "work")));
        services.AddSingleton<LastPageByDatabase>();
        services.AddSingleton<TrackerService>();
        services.AddSingleton<BackupService>();
        services.AddSingleton(_ => CreateCatalogueHttpClient());
        services.AddSingleton<OpenLibraryClient>();

        services.AddSingleton<IDialogs, Dialogs>();
        services.AddSingleton<CoverStore>();
        services.AddSingleton<CoverDownloader>();
        services.AddSingleton<ProgressLogger>();
        services.AddSingleton<BackupFiles>();
        services.AddSingleton<Reminders>();

        services.AddTransient<HomeViewModel>().AddTransient<HomePage>();
        services.AddTransient<LibraryViewModel>().AddTransient<LibraryPage>();
        services.AddTransient<UpNextViewModel>().AddTransient<UpNextPage>();
        services.AddTransient<StatsViewModel>().AddTransient<StatsPage>();
        services.AddTransient<BookViewModel>().AddTransient<BookPage>();
        services.AddTransient<EditBookViewModel>().AddTransient<EditBookPage>();
        services.AddTransient<FindBookViewModel>().AddTransient<FindBookPage>();
        services.AddTransient<TimerViewModel>().AddTransient<TimerPage>();
        services.AddTransient<SessionViewModel>().AddTransient<SessionPage>();
        services.AddTransient<NoteViewModel>().AddTransient<NotePage>();
        services.AddTransient<ImportViewModel>().AddTransient<ImportPage>();
        services.AddTransient<FinishViewModel>().AddTransient<FinishPage>();
        services.AddTransient<SettingsViewModel>().AddTransient<SettingsPage>();

        return builder.Build();
    }

    /// <summary>Names the app and nothing else: no device details and no contact address.</summary>
    private static HttpClient CreateCatalogueHttpClient()
    {
        var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"LastPageBy/{AppInfo.Current.Version.ToString(2)}");
        return http;
    }
}
