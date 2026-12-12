using Microsoft.Extensions.Logging;
using PagePace.App.Services;
using PagePace.App.ViewModels;
using PagePace.App.Views;
using PagePace.Core.Backup;
using PagePace.Core.Data;
using PagePace.Core.Tracking;

namespace PagePace.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif

        var services = builder.Services;

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new AppPaths(
            FileSystem.AppDataDirectory, Path.Combine(FileSystem.CacheDirectory, "work")));
        services.AddSingleton<PagePaceDatabase>();
        services.AddSingleton<TrackerService>();
        services.AddSingleton<BackupService>();

        services.AddSingleton<IDialogs, Dialogs>();
        services.AddSingleton<CoverStore>();
        services.AddSingleton<ProgressLogger>();
        services.AddSingleton<BackupFiles>();

        services.AddTransient<HomeViewModel>().AddTransient<HomePage>();
        services.AddTransient<LibraryViewModel>().AddTransient<LibraryPage>();
        services.AddTransient<BookViewModel>().AddTransient<BookPage>();
        services.AddTransient<EditBookViewModel>().AddTransient<EditBookPage>();
        services.AddTransient<SessionViewModel>().AddTransient<SessionPage>();
        services.AddTransient<FinishViewModel>().AddTransient<FinishPage>();
        services.AddTransient<SettingsViewModel>().AddTransient<SettingsPage>();

        return builder.Build();
    }
}
