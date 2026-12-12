using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class SettingsPage : LoadingPage
{
    public SettingsPage(SettingsViewModel viewModel) : base(viewModel) => InitializeComponent();
}
