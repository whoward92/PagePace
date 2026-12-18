using LastPageBy.App.Services;
using LastPageBy.App.Views;

namespace LastPageBy.App;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();

        Routing.RegisterRoute(Routes.Book, typeof(BookPage));
        Routing.RegisterRoute(Routes.EditBook, typeof(EditBookPage));
        Routing.RegisterRoute(Routes.Session, typeof(SessionPage));
        Routing.RegisterRoute(Routes.Finish, typeof(FinishPage));
        Routing.RegisterRoute(Routes.Settings, typeof(SettingsPage));
        Routing.RegisterRoute(Routes.FindBook, typeof(FindBookPage));
        Routing.RegisterRoute(Routes.Timer, typeof(TimerPage));
        Routing.RegisterRoute(Routes.Note, typeof(NotePage));
        Routing.RegisterRoute(Routes.Import, typeof(ImportPage));
#if ANDROID
        Routing.RegisterRoute(Routes.Scan, typeof(ScanPage));
#endif
    }
}
