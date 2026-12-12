namespace PagePace.App;

public partial class App : Application
{
    public App() => InitializeComponent();

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new AppShell()) { Title = "PagePace", Width = 480, Height = 860 };
}
