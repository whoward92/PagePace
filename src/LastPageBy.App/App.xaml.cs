using LastPageBy.App.Services;

namespace LastPageBy.App;

public partial class App : Application
{
    private readonly Reminders _reminders;

    public App(Reminders reminders)
    {
        InitializeComponent();
        _reminders = reminders;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new AppShell()) { Title = "Last Page By", Width = 480, Height = 860 };

        // Reminders are only set two weeks ahead, so each visit carries them further on.
        window.Created += (_, _) => _ = _reminders.RefreshAsync();
        window.Resumed += (_, _) => _ = _reminders.RefreshAsync();
        return window;
    }
}
