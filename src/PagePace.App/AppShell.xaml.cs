using PagePace.App.Services;
using PagePace.App.Views;

namespace PagePace.App;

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
    }
}
